using SagaFlow.Application.Abstractions;
using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Enums;
using SagaFlow.Domain.Exceptions;

namespace SagaFlow.UnitTests.Support;

internal sealed class InMemorySagaStore : ISagaStore
{
    private readonly Dictionary<Guid, SagaInstance> _sagas = [];
    private readonly object _gate = new();

    public Task AddAsync(SagaInstance instance, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(instance.IdempotencyKey) &&
                _sagas.Values.Any(s => s.IdempotencyKey == instance.IdempotencyKey))
            {
                throw new DuplicateIdempotencyKeyException(instance.IdempotencyKey);
            }

            _sagas[instance.Id] = Clone(instance);
        }

        return Task.CompletedTask;
    }

    public Task<SagaInstance?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return Task.FromResult(_sagas.TryGetValue(id, out var saga) ? Clone(saga) : null);
        }
    }

    public Task<SagaInstance?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var match = _sagas.Values.FirstOrDefault(s => s.IdempotencyKey == idempotencyKey);
            return Task.FromResult(match is null ? null : Clone(match));
        }
    }

    public Task UpdateAsync(SagaInstance instance, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_sagas.TryGetValue(instance.Id, out var existing))
            {
                throw new InvalidOperationException($"Saga '{instance.Id}' was not found.");
            }

            if (existing.Version != instance.Version)
            {
                throw new SagaConcurrencyException(instance.Id, instance.Version);
            }

            instance.Version++;
            _sagas[instance.Id] = Clone(instance);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SagaInstance>> ListAsync(SagaListQuery query, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            IEnumerable<SagaInstance> q = _sagas.Values;
            if (query.Status is { } status)
            {
                q = q.Where(s => s.Status == status);
            }

            if (!string.IsNullOrWhiteSpace(query.DefinitionName))
            {
                q = q.Where(s => s.DefinitionName == query.DefinitionName);
            }

            var items = q.OrderByDescending(s => s.CreatedAt)
                .Skip(Math.Max(query.Skip, 0))
                .Take(query.Take <= 0 ? 50 : query.Take)
                .Select(Clone)
                .ToArray();
            return Task.FromResult<IReadOnlyList<SagaInstance>>(items);
        }
    }

    public Task<IReadOnlyList<SagaInstance>> FindPendingAsync(int take, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var items = _sagas.Values.Where(s => s.Status == SagaStatus.Pending)
                .OrderBy(s => s.CreatedAt)
                .Take(take)
                .Select(Clone)
                .ToArray();
            return Task.FromResult<IReadOnlyList<SagaInstance>>(items);
        }
    }

    public Task<IReadOnlyList<SagaInstance>> FindDueRetriesAsync(DateTimeOffset now, int take, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var items = _sagas.Values
                .Where(s =>
                    (s.Status is SagaStatus.Running or SagaStatus.Compensating) &&
                    s.NextAttemptAt is { } next &&
                    next <= now)
                .Take(take)
                .Select(Clone)
                .ToArray();
            return Task.FromResult<IReadOnlyList<SagaInstance>>(items);
        }
    }

    public Task<IReadOnlyList<SagaInstance>> FindStuckAsync(
        DateTimeOffset now,
        TimeSpan staleAfter,
        int take,
        CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var staleBefore = now - staleAfter;
            var items = _sagas.Values
                .Where(s =>
                    (s.Status is SagaStatus.Running or SagaStatus.Compensating) &&
                    s.IsLeaseExpired(now) &&
                    s.UpdatedAt <= staleBefore)
                .Take(take)
                .Select(Clone)
                .ToArray();
            return Task.FromResult<IReadOnlyList<SagaInstance>>(items);
        }
    }

    public void Seed(SagaInstance instance)
    {
        lock (_gate)
        {
            _sagas[instance.Id] = Clone(instance);
        }
    }

    private static SagaInstance Clone(SagaInstance source)
    {
        return new SagaInstance
        {
            Id = source.Id,
            DefinitionName = source.DefinitionName,
            DefinitionVersion = source.DefinitionVersion,
            Status = source.Status,
            CurrentStepIndex = source.CurrentStepIndex,
            CompensationStepIndex = source.CompensationStepIndex,
            InputJson = source.InputJson,
            OutputJson = source.OutputJson,
            Error = source.Error,
            IdempotencyKey = source.IdempotencyKey,
            Version = source.Version,
            CancelRequested = source.CancelRequested,
            CreatedAt = source.CreatedAt,
            UpdatedAt = source.UpdatedAt,
            StartedAt = source.StartedAt,
            CompletedAt = source.CompletedAt,
            NextAttemptAt = source.NextAttemptAt,
            LeaseExpiresAt = source.LeaseExpiresAt,
            LeaseOwner = source.LeaseOwner,
            Steps = source.Steps.Select(CloneStep).ToList()
        };
    }

    private static StepExecutionRecord CloneStep(StepExecutionRecord source) => new()
    {
        Id = source.Id,
        SagaInstanceId = source.SagaInstanceId,
        StepIndex = source.StepIndex,
        StepName = source.StepName,
        Direction = source.Direction,
        Status = source.Status,
        AttemptCount = source.AttemptCount,
        IdempotencyKey = source.IdempotencyKey,
        InputJson = source.InputJson,
        OutputJson = source.OutputJson,
        Error = source.Error,
        DurationMs = source.DurationMs,
        CreatedAt = source.CreatedAt,
        UpdatedAt = source.UpdatedAt,
        StartedAt = source.StartedAt,
        CompletedAt = source.CompletedAt
    };
}
