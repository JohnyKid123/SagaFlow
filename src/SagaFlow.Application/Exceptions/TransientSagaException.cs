namespace SagaFlow.Application.Exceptions;

public sealed class TransientSagaException : Exception
{
    public TransientSagaException(string message)
        : base(message)
    {
    }

    public TransientSagaException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
