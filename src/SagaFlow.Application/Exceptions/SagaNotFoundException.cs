namespace SagaFlow.Application.Exceptions;

public sealed class SagaNotFoundException : Exception
{
    public SagaNotFoundException(Guid sagaId)
        : base($"Saga '{sagaId}' was not found.")
    {
        SagaId = sagaId;
    }

    public Guid SagaId { get; }
}
