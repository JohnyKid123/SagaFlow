using System.Collections.Concurrent;
using SagaFlow.Application.Abstractions;
using SagaFlow.Application.Exceptions;
using SagaFlow.Domain.Models;

namespace SagaFlow.Application.Definitions;

public sealed class SagaDefinitionRegistry : ISagaDefinitionRegistry
{
    private readonly ConcurrentDictionary<string, SagaDefinition> _definitions = new(StringComparer.OrdinalIgnoreCase);

    public void Register(SagaDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();

        if (!_definitions.TryAdd(definition.Name, definition))
        {
            throw new InvalidOperationException($"Saga definition '{definition.Name}' is already registered.");
        }
    }

    public SagaDefinition GetRequired(string name)
    {
        if (TryGet(name, out var definition) && definition is not null)
        {
            return definition;
        }

        throw new UnknownSagaDefinitionException(name);
    }

    public bool TryGet(string name, out SagaDefinition? definition)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            definition = null;
            return false;
        }

        return _definitions.TryGetValue(name, out definition);
    }

    public IReadOnlyList<SagaDefinition> List() =>
        _definitions.Values.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    public IReadOnlyList<SagaDefinitionBlueprint> ListBlueprints() =>
        List().Select(d => d.ToBlueprint()).ToArray();
}
