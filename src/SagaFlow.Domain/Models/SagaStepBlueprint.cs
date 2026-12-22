namespace SagaFlow.Domain.Models;

/// <summary>
/// Serializable metadata for a single saga step, including retry and timeout policy.
/// </summary>
public sealed class SagaStepBlueprint
{
    public required string Name { get; init; }

    public required string ActionHandler { get; init; }

    public string? CompensationHandler { get; init; }

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    public int MaxRetries { get; init; } = 3;

    public BackoffPolicy Backoff { get; init; } = BackoffPolicy.Default;

    public bool HasCompensation => !string.IsNullOrWhiteSpace(CompensationHandler);
}
