namespace SagaFlow.Domain.Models;

/// <summary>
/// Serializable saga definition: an ordered graph of steps.
/// </summary>
public sealed class SagaDefinitionBlueprint
{
    public required string Name { get; init; }

    public int Version { get; init; } = 1;

    public string? Description { get; init; }

    public required IReadOnlyList<SagaStepBlueprint> Steps { get; init; }
}
