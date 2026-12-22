using SagaFlow.Domain.Models;

namespace SagaFlow.Application.Definitions;

public sealed class SagaDefinition
{
    public required string Name { get; init; }

    public int Version { get; init; } = 1;

    public string? Description { get; init; }

    public required IReadOnlyList<SagaStep> Steps { get; init; }

    public SagaDefinitionBlueprint ToBlueprint() => new()
    {
        Name = Name,
        Version = Version,
        Description = Description,
        Steps = Steps.Select(s => s.ToBlueprint()).ToArray()
    };

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidOperationException("Saga definition name is required.");
        }

        if (Steps.Count == 0)
        {
            throw new InvalidOperationException($"Saga '{Name}' must declare at least one step.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in Steps)
        {
            if (string.IsNullOrWhiteSpace(step.Name))
            {
                throw new InvalidOperationException($"Saga '{Name}' contains a step without a name.");
            }

            if (!names.Add(step.Name))
            {
                throw new InvalidOperationException($"Saga '{Name}' contains duplicate step name '{step.Name}'.");
            }

            if (step.MaxRetries < 1)
            {
                throw new InvalidOperationException($"Step '{step.Name}' MaxRetries must be at least 1 (total attempts).");
            }

            if (step.Timeout <= TimeSpan.Zero)
            {
                throw new InvalidOperationException($"Step '{step.Name}' timeout must be positive.");
            }

            step.Backoff.Validate();
        }
    }
}
