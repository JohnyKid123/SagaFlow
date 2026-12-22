using SagaFlow.Application.Abstractions;
using SagaFlow.Domain.Models;

namespace SagaFlow.Application.Definitions;

public sealed class SagaStep
{
    public required string Name { get; init; }

    public required ISagaStepHandler Action { get; init; }

    public ISagaStepHandler? Compensation { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxRetries { get; init; } = 3;

    public BackoffPolicy Backoff { get; init; } = BackoffPolicy.Default;

    public SagaStepBlueprint ToBlueprint() => new()
    {
        Name = Name,
        ActionHandler = Action.Name,
        CompensationHandler = Compensation?.Name,
        Timeout = Timeout,
        MaxRetries = MaxRetries,
        Backoff = Backoff
    };
}
