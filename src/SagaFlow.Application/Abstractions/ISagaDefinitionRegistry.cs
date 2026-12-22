using SagaFlow.Application.Definitions;
using SagaFlow.Domain.Models;

namespace SagaFlow.Application.Abstractions;

public interface ISagaDefinitionRegistry
{
    void Register(SagaDefinition definition);

    SagaDefinition GetRequired(string name);

    bool TryGet(string name, out SagaDefinition? definition);

    IReadOnlyList<SagaDefinition> List();

    IReadOnlyList<SagaDefinitionBlueprint> ListBlueprints();
}
