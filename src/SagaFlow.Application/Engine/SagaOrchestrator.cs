using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SagaFlow.Application.Abstractions;
using SagaFlow.Application.Definitions;
using SagaFlow.Application.Exceptions;
using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Enums;
using SagaFlow.Domain.Exceptions;
using SagaFlow.Domain.Retry;
using SagaFlow.Domain.StateMachine;

namespace SagaFlow.Application.Engine;

/// <summary>
/// Crash-safe saga orchestrator. Forward steps run sequentially; terminal failure
/// compensates previously completed steps in strict reverse order. Checkpoints are
/// persisted after every attempt so recovery can resume from the last durable state.
/// </summary>
public sealed class SagaOrchestrator : ISagaOrchestrator
{
    private readonly ISagaStore _store;
    private readonly ISagaDefinitionRegistry _registry;
    private readonly IClock _clock;
    private readonly IDelay _delay;
    private readonly IRandomSource _random;
    private readonly ISagaMetrics _metrics;
    private readonly SagaOrchestratorOptions _options;
    private readonly SagaExecutionGate _gate;
    private readonly ILogger<SagaOrchestrator> _logger;
    private readonly string _ownerId = Guid.NewGuid().ToString("N");

    public SagaOrchestrator(
        ISagaStore store,
        ISagaDefinitionRegistry registry,
        IClock clock,
        IDelay delay,
        IRandomSource random,
        ISagaMetrics metrics,
        SagaExecutionGate gate,
        IOptions<SagaOrchestratorOptions> options,
        ILogger<SagaOrchestrator> logger)
    {
        _store = store;
        _registry = registry;
        _clock = clock;
        _delay = delay;
        _random = random;
        _metrics = metrics;
        _gate = gate;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<SagaInstance> StartAsync(StartSagaCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.DefinitionName);
        ArgumentNullException.ThrowIfNull(command.InputJson);

        if (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
        {
            var existing = await _store.FindByIdempotencyKeyAsync(command.IdempotencyKey.Trim(), cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null)
            {
                return existing;
            }
        }

        var definition = _registry.GetRequired(command.DefinitionName);
        var now = _clock.UtcNow;
        var instance = SagaInstance.Create(
            definition.Name,
            definition.Version,
            command.InputJson,
            command.IdempotencyKey,
            now);

        try
        {
            await _store.AddAsync(instance, cancellationToken).ConfigureAwait(false);
        }
        catch (DuplicateIdempotencyKeyException) when (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
        {
            var raced = await _store.FindByIdempotencyKeyAsync(command.IdempotencyKey.Trim(), cancellationToken)
                .ConfigureAwait(false);
            if (raced is not null)
            {
                return raced;
            }

            throw;
        }

        _metrics.SagaStarted(definition.Name);
        _logger.LogInformation("Started saga {SagaId} ({Definition})", instance.Id, definition.Name);

        if (command.ProcessImmediately)
        {
            return await ProcessAsync(instance.Id, cancellationToken).ConfigureAwait(false);
        }

        return instance;
    }

    public async Task<SagaInstance> ProcessAsync(Guid sagaId, CancellationToken cancellationToken)
    {
        await using var lease = await _gate.AcquireAsync(sagaId, cancellationToken).ConfigureAwait(false);
        return await ExecuteWithConcurrencyRetryAsync(
            sagaId,
            instance => ProcessCoreAsync(instance, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<SagaInstance> ResumeAsync(Guid sagaId, ResumeSagaCommand? command, CancellationToken cancellationToken)
    {
        _metrics.ResumeRequested();

        await using var lease = await _gate.AcquireAsync(sagaId, cancellationToken).ConfigureAwait(false);
        return await ExecuteWithConcurrencyRetryAsync(
            sagaId,
            async instance =>
            {
                if (instance.Status != SagaStatus.Faulted)
                {
                    throw new SagaConflictException(
                        $"Saga '{sagaId}' is in state {instance.Status} and cannot be resumed. Only Faulted (DLQ) sagas can be resumed.");
                }

                if (command?.ClearFaults == true || !string.IsNullOrWhiteSpace(command?.InputJson))
                {
                    instance.InputJson = ApplyResumeInput(instance.InputJson, command);
                }

                var now = _clock.UtcNow;
                var resumeCompensation = ShouldResumeCompensation(instance);
                instance.Error = null;
                instance.CompletedAt = null;
                instance.NextAttemptAt = null;

                if (resumeCompensation)
                {
                    instance.TransitionTo(SagaStatus.Compensating, now);
                    ResetFailedCompensation(instance, now);
                }
                else
                {
                    instance.TransitionTo(SagaStatus.Running, now);
                    ResetFailedForwardStep(instance, now);
                }

                await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                return await ProcessCoreAsync(instance, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<SagaInstance> CancelAsync(Guid sagaId, CancellationToken cancellationToken)
    {
        await using var lease = await _gate.AcquireAsync(sagaId, cancellationToken).ConfigureAwait(false);
        return await ExecuteWithConcurrencyRetryAsync(
            sagaId,
            async instance =>
            {
                if (SagaStateMachine.IsTerminal(instance.Status))
                {
                    throw new SagaConflictException($"Saga '{sagaId}' is already {instance.Status} and cannot be cancelled.");
                }

                if (instance.Status == SagaStatus.Faulted)
                {
                    throw new SagaConflictException($"Saga '{sagaId}' is Faulted. Resume it from the DLQ or leave it parked.");
                }

                var now = _clock.UtcNow;
                instance.CancelRequested = true;
                instance.Touch(now);

                if (instance.Status == SagaStatus.Pending)
                {
                    instance.TransitionTo(SagaStatus.Compensated, now);
                    instance.Error = "Cancelled before execution started.";
                    await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                    _metrics.SagaCompleted(instance.DefinitionName, SagaStatus.Compensated);
                    return instance;
                }

                if (instance.Status == SagaStatus.Running)
                {
                    await BeginCompensationAsync(instance, "Cancelled by operator.", cancellationToken)
                        .ConfigureAwait(false);
                }

                return await ProcessCoreAsync(instance, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> RecoverStuckSagasAsync(CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        var stuck = await _store.FindStuckAsync(now, _options.StuckThreshold, _options.PollBatchSize, cancellationToken)
            .ConfigureAwait(false);

        var recovered = 0;
        foreach (var saga in stuck)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _logger.LogWarning("Recovering stuck saga {SagaId} in state {Status} at step {Step}", saga.Id, saga.Status, saga.CurrentStepIndex);
                await ProcessAsync(saga.Id, cancellationToken).ConfigureAwait(false);
                recovered++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Failed to recover saga {SagaId}", saga.Id);
            }
        }

        if (recovered > 0)
        {
            _metrics.RecoveryRun(recovered);
        }

        return recovered;
    }

    public async Task<int> ProcessDueWorkAsync(CancellationToken cancellationToken)
    {
        var processed = 0;
        processed += await RecoverStuckSagasAsync(cancellationToken).ConfigureAwait(false);

        var pending = await _store.FindPendingAsync(_options.PollBatchSize, cancellationToken).ConfigureAwait(false);
        foreach (var saga in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ProcessAsync(saga.Id, cancellationToken).ConfigureAwait(false);
            processed++;
        }

        var due = await _store.FindDueRetriesAsync(_clock.UtcNow, _options.PollBatchSize, cancellationToken)
            .ConfigureAwait(false);
        foreach (var saga in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ProcessAsync(saga.Id, cancellationToken).ConfigureAwait(false);
            processed++;
        }

        return processed;
    }

    public async Task<SagaInstance> GetRequiredAsync(Guid sagaId, CancellationToken cancellationToken)
    {
        var instance = await _store.GetAsync(sagaId, cancellationToken).ConfigureAwait(false);
        return instance ?? throw new SagaNotFoundException(sagaId);
    }

    private async Task<SagaInstance> ProcessCoreAsync(SagaInstance instance, CancellationToken cancellationToken)
    {
        if (SagaStateMachine.IsTerminal(instance.Status) || instance.Status == SagaStatus.Faulted)
        {
            return instance;
        }

        var now = _clock.UtcNow;
        if (instance.NextAttemptAt is { } next && next > now)
        {
            return instance;
        }

        if (!instance.IsLeaseExpired(now) &&
            !string.Equals(instance.LeaseOwner, _ownerId, StringComparison.Ordinal))
        {
            return instance;
        }

        instance.AcquireLease(_ownerId, now.Add(_options.LeaseDuration), now);
        await PersistAsync(instance, cancellationToken).ConfigureAwait(false);

        var definition = _registry.GetRequired(instance.DefinitionName);

        if (instance.Status == SagaStatus.Pending)
        {
            instance.TransitionTo(SagaStatus.Running, _clock.UtcNow);
            await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
        }

        if (instance.CancelRequested && instance.Status == SagaStatus.Running)
        {
            await BeginCompensationAsync(instance, "Cancelled by operator.", cancellationToken).ConfigureAwait(false);
        }

        if (instance.Status == SagaStatus.Running)
        {
            await ExecuteForwardAsync(instance, definition, cancellationToken).ConfigureAwait(false);
        }

        if (instance.Status == SagaStatus.Compensating)
        {
            await ExecuteCompensationAsync(instance, definition, cancellationToken).ConfigureAwait(false);
        }

        if (!SagaStateMachine.IsTerminal(instance.Status) && instance.Status != SagaStatus.Faulted)
        {
            instance.ReleaseLease(_clock.UtcNow);
            await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
        }

        return instance;
    }

    private async Task ExecuteForwardAsync(SagaInstance instance, SagaDefinition definition, CancellationToken cancellationToken)
    {
        while (instance.CurrentStepIndex < definition.Steps.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (instance.CancelRequested)
            {
                await BeginCompensationAsync(instance, "Cancelled by operator.", cancellationToken).ConfigureAwait(false);
                return;
            }

            var stepIndex = instance.CurrentStepIndex;
            var step = definition.Steps[stepIndex];
            var record = GetOrCreateStep(instance, stepIndex, step.Name, StepDirection.Forward, instance.InputJson);

            if (record.Status == StepExecutionStatus.Succeeded)
            {
                instance.CurrentStepIndex++;
                instance.Touch(_clock.UtcNow);
                await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var succeeded = await ExecuteStepWithRetryAsync(
                instance,
                definition,
                step,
                record,
                isCompensation: false,
                cancellationToken).ConfigureAwait(false);

            if (!succeeded)
            {
                var error = record.Error ?? $"Step '{step.Name}' failed.";
                await BeginCompensationAsync(instance, error, cancellationToken).ConfigureAwait(false);
                return;
            }

            instance.CurrentStepIndex++;
            instance.OutputJson = record.OutputJson;
            instance.Error = null;
            instance.NextAttemptAt = null;
            instance.Touch(_clock.UtcNow);
            await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
        }

        var completedAt = _clock.UtcNow;
        instance.TransitionTo(SagaStatus.Completed, completedAt);
        instance.Error = null;
        await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
        _metrics.SagaCompleted(instance.DefinitionName, SagaStatus.Completed);
        _logger.LogInformation("Saga {SagaId} completed", instance.Id);
    }

    private async Task ExecuteCompensationAsync(SagaInstance instance, SagaDefinition definition, CancellationToken cancellationToken)
    {
        if (instance.CompensationStepIndex < 0)
        {
            instance.CompensationStepIndex = LastCompensableIndex(instance, definition);
        }

        while (instance.CompensationStepIndex >= 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var stepIndex = instance.CompensationStepIndex;
            var step = definition.Steps[stepIndex];
            var forward = instance.FindStep(stepIndex, StepDirection.Forward);

            if (forward is null || forward.Status != StepExecutionStatus.Succeeded || step.Compensation is null)
            {
                instance.CompensationStepIndex--;
                instance.Touch(_clock.UtcNow);
                await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var record = GetOrCreateStep(instance, stepIndex, step.Name, StepDirection.Compensation, instance.InputJson);
            if (record.Status == StepExecutionStatus.Compensated || record.Status == StepExecutionStatus.Skipped)
            {
                instance.CompensationStepIndex--;
                instance.Touch(_clock.UtcNow);
                await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var succeeded = await ExecuteStepWithRetryAsync(
                instance,
                definition,
                step,
                record,
                isCompensation: true,
                cancellationToken).ConfigureAwait(false);

            if (!succeeded)
            {
                var now = _clock.UtcNow;
                instance.Error = record.Error ?? $"Compensation of '{step.Name}' failed.";
                instance.TransitionTo(SagaStatus.Faulted, now);
                await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                _metrics.SagaCompleted(instance.DefinitionName, SagaStatus.Faulted);
                _logger.LogError("Saga {SagaId} moved to DLQ after compensation failure at {Step}", instance.Id, step.Name);
                return;
            }

            forward.Status = StepExecutionStatus.Compensated;
            forward.UpdatedAt = _clock.UtcNow;
            instance.CompensationStepIndex--;
            instance.NextAttemptAt = null;
            instance.Touch(_clock.UtcNow);
            await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
        }

        var completedAt = _clock.UtcNow;
        instance.TransitionTo(SagaStatus.Compensated, completedAt);
        await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
        _metrics.SagaCompleted(instance.DefinitionName, SagaStatus.Compensated);
        _logger.LogInformation("Saga {SagaId} compensated", instance.Id);
    }

    private async Task<bool> ExecuteStepWithRetryAsync(
        SagaInstance instance,
        SagaDefinition definition,
        SagaStep step,
        StepExecutionRecord record,
        bool isCompensation,
        CancellationToken cancellationToken)
    {
        var handler = isCompensation ? step.Compensation! : step.Action;
        var maxAttempts = step.MaxRetries;

        while (record.AttemptCount < maxAttempts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (record.AttemptCount > 0)
            {
                var delay = BackoffCalculator.ComputeDelay(step.Backoff, record.AttemptCount, _random.NextUnit());
                instance.NextAttemptAt = _clock.UtcNow.Add(delay);
                instance.Touch(_clock.UtcNow);
                await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                _metrics.StepRetried(definition.Name, step.Name);
                if (delay > TimeSpan.Zero)
                {
                    await _delay.Delay(delay, cancellationToken).ConfigureAwait(false);
                }
            }

            record.AttemptCount++;
            record.Status = isCompensation ? StepExecutionStatus.Compensating : StepExecutionStatus.Running;
            record.StartedAt ??= _clock.UtcNow;
            record.UpdatedAt = _clock.UtcNow;
            record.Error = null;
            instance.NextAttemptAt = null;
            instance.AcquireLease(_ownerId, _clock.UtcNow.Add(_options.LeaseDuration), _clock.UtcNow);
            await PersistAsync(instance, cancellationToken).ConfigureAwait(false);

            var started = _clock.UtcNow;
            try
            {
                var output = await InvokeHandlerAsync(instance, step, record, handler, isCompensation, cancellationToken)
                    .ConfigureAwait(false);

                record.OutputJson = output;
                record.Status = isCompensation ? StepExecutionStatus.Compensated : StepExecutionStatus.Succeeded;
                record.Error = null;
                record.CompletedAt = _clock.UtcNow;
                record.DurationMs = (long)(record.CompletedAt.Value - started).TotalMilliseconds;
                record.UpdatedAt = record.CompletedAt.Value;
                instance.Touch(record.UpdatedAt);
                await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                _metrics.StepSucceeded(definition.Name, step.Name, isCompensation);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var transient = IsTransient(ex);
                record.Error = ex.Message;
                record.Status = isCompensation ? StepExecutionStatus.CompensationFailed : StepExecutionStatus.Failed;
                record.DurationMs = (long)(_clock.UtcNow - started).TotalMilliseconds;
                record.UpdatedAt = _clock.UtcNow;
                instance.Error = ex.Message;
                instance.Touch(record.UpdatedAt);
                await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                _metrics.StepFailed(definition.Name, step.Name, isCompensation);

                _logger.LogWarning(
                    ex,
                    "Saga {SagaId} step {Step} ({Direction}) attempt {Attempt}/{Max} failed ({FailureKind})",
                    instance.Id,
                    step.Name,
                    isCompensation ? "compensation" : "forward",
                    record.AttemptCount,
                    maxAttempts,
                    transient ? "transient" : "permanent");

                if (!transient || record.AttemptCount >= maxAttempts)
                {
                    record.CompletedAt = _clock.UtcNow;
                    await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
                    return false;
                }
            }
        }

        return record.Status is StepExecutionStatus.Succeeded or StepExecutionStatus.Compensated;
    }

    private async Task<string> InvokeHandlerAsync(
        SagaInstance instance,
        SagaStep step,
        StepExecutionRecord record,
        ISagaStepHandler handler,
        bool isCompensation,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(step.Timeout);

        var forward = instance.FindStep(record.StepIndex, StepDirection.Forward);
        var context = new SagaStepContext
        {
            SagaId = instance.Id,
            SagaDefinitionName = instance.DefinitionName,
            StepName = step.Name,
            StepIndex = record.StepIndex,
            IdempotencyKey = record.IdempotencyKey,
            InputJson = instance.InputJson,
            ForwardOutputJson = forward?.OutputJson,
            Attempt = record.AttemptCount,
            IsCompensation = isCompensation
        };

        try
        {
            return await handler.ExecuteAsync(context, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TransientSagaException($"Step '{step.Name}' timed out after {step.Timeout}.");
        }
    }

    private async Task BeginCompensationAsync(SagaInstance instance, string error, CancellationToken cancellationToken)
    {
        if (instance.Status == SagaStatus.Compensating)
        {
            return;
        }

        var now = _clock.UtcNow;
        instance.Error = error;
        instance.TransitionTo(SagaStatus.Compensating, now);
        var definition = _registry.GetRequired(instance.DefinitionName);
        instance.CompensationStepIndex = LastCompensableIndex(instance, definition);
        await PersistAsync(instance, cancellationToken).ConfigureAwait(false);
        _metrics.CompensationStarted(instance.DefinitionName);
        _logger.LogInformation("Saga {SagaId} starting reverse compensation from step {Step}", instance.Id, instance.CompensationStepIndex);
    }

    private static int LastCompensableIndex(SagaInstance instance, SagaDefinition definition)
    {
        for (var i = definition.Steps.Count - 1; i >= 0; i--)
        {
            var forward = instance.FindStep(i, StepDirection.Forward);
            if (forward?.Status == StepExecutionStatus.Succeeded)
            {
                return i;
            }
        }

        return -1;
    }

    private StepExecutionRecord GetOrCreateStep(
        SagaInstance instance,
        int stepIndex,
        string stepName,
        StepDirection direction,
        string? inputJson)
    {
        var existing = instance.FindStep(stepIndex, direction);
        if (existing is not null)
        {
            return existing;
        }

        var created = StepExecutionRecord.Create(instance.Id, stepIndex, stepName, direction, inputJson, _clock.UtcNow);
        instance.Steps.Add(created);
        return created;
    }

    private async Task PersistAsync(SagaInstance instance, CancellationToken cancellationToken)
    {
        await _store.UpdateAsync(instance, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SagaInstance> ExecuteWithConcurrencyRetryAsync(
        Guid sagaId,
        Func<SagaInstance, Task<SagaInstance>> action,
        CancellationToken cancellationToken)
    {
        SagaConcurrencyException? last = null;
        for (var attempt = 1; attempt <= _options.MaxConcurrencyRetries; attempt++)
        {
            var instance = await GetRequiredAsync(sagaId, cancellationToken).ConfigureAwait(false);
            try
            {
                return await action(instance).ConfigureAwait(false);
            }
            catch (SagaConcurrencyException ex)
            {
                last = ex;
                _logger.LogWarning("Concurrency conflict on saga {SagaId} attempt {Attempt}", sagaId, attempt);
            }
        }

        throw last ?? new SagaConcurrencyException(sagaId, -1);
    }

    private static bool IsTransient(Exception ex) =>
        ex is TransientSagaException or TimeoutException or HttpRequestException or IOException
        || (ex is OperationCanceledException);

    private static bool ShouldResumeCompensation(SagaInstance instance)
    {
        if (instance.CancelRequested)
        {
            return true;
        }

        return instance.Steps.Any(s =>
            s.Direction == StepDirection.Compensation &&
            s.Status is StepExecutionStatus.CompensationFailed or StepExecutionStatus.Compensating or StepExecutionStatus.Failed);
    }

    private static void ResetFailedCompensation(SagaInstance instance, DateTimeOffset now)
    {
        foreach (var step in instance.Steps.Where(s =>
                     s.Direction == StepDirection.Compensation &&
                     s.Status is StepExecutionStatus.CompensationFailed or StepExecutionStatus.Failed))
        {
            step.Status = StepExecutionStatus.Pending;
            step.AttemptCount = 0;
            step.Error = null;
            step.CompletedAt = null;
            step.UpdatedAt = now;
        }
    }

    private static void ResetFailedForwardStep(SagaInstance instance, DateTimeOffset now)
    {
        foreach (var step in instance.Steps.Where(s =>
                     s.Direction == StepDirection.Forward &&
                     s.Status is StepExecutionStatus.Failed or StepExecutionStatus.Running))
        {
            step.Status = StepExecutionStatus.Pending;
            step.AttemptCount = 0;
            step.Error = null;
            step.CompletedAt = null;
            step.UpdatedAt = now;
        }
    }

    private static string ApplyResumeInput(string currentInput, ResumeSagaCommand? command)
    {
        if (!string.IsNullOrWhiteSpace(command?.InputJson))
        {
            return command.InputJson;
        }

        if (command?.ClearFaults != true)
        {
            return currentInput;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(string.IsNullOrWhiteSpace(currentInput) ? "{}" : currentInput);
            var buffer = new System.Buffers.ArrayBufferWriter<byte>();
            using (var writer = new System.Text.Json.Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (property.NameEquals("faults"))
                    {
                        continue;
                    }

                    property.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
        catch (System.Text.Json.JsonException)
        {
            return currentInput;
        }
    }
}
