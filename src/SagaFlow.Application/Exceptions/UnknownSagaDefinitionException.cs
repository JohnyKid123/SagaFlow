namespace SagaFlow.Application.Exceptions;

public sealed class UnknownSagaDefinitionException : Exception
{
    public UnknownSagaDefinitionException(string definitionName)
        : base($"Saga definition '{definitionName}' is not registered.")
    {
        DefinitionName = definitionName;
    }

    public string DefinitionName { get; }
}
