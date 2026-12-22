namespace SagaFlow.Application.Abstractions;

public interface ISagaStepHandler
{
    string Name { get; }

    Task<string> ExecuteAsync(SagaStepContext context, CancellationToken cancellationToken);
}

public sealed class SagaStepContext
{
    public required Guid SagaId { get; init; }

    public required string SagaDefinitionName { get; init; }

    public required string StepName { get; init; }

    public required int StepIndex { get; init; }

    public required string IdempotencyKey { get; init; }

    public required string InputJson { get; init; }

    public string? ForwardOutputJson { get; init; }

    public required int Attempt { get; init; }

    public required bool IsCompensation { get; init; }
}
