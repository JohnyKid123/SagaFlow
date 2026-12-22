using SagaFlow.Domain.Entities;

namespace SagaFlow.Application.Abstractions;

public interface ISagaOrchestrator
{
    Task<SagaInstance> StartAsync(StartSagaCommand command, CancellationToken cancellationToken);

    Task<SagaInstance> ProcessAsync(Guid sagaId, CancellationToken cancellationToken);

    Task<SagaInstance> ResumeAsync(Guid sagaId, ResumeSagaCommand? command, CancellationToken cancellationToken);

    Task<SagaInstance> CancelAsync(Guid sagaId, CancellationToken cancellationToken);

    Task<int> RecoverStuckSagasAsync(CancellationToken cancellationToken);

    Task<int> ProcessDueWorkAsync(CancellationToken cancellationToken);

    Task<SagaInstance> GetRequiredAsync(Guid sagaId, CancellationToken cancellationToken);
}

public sealed class StartSagaCommand
{
    public required string DefinitionName { get; init; }

    public required string InputJson { get; init; }

    public string? IdempotencyKey { get; init; }

    public bool ProcessImmediately { get; init; } = true;
}

public sealed class ResumeSagaCommand
{
    public string? InputJson { get; init; }

    public bool ClearFaults { get; init; }
}
