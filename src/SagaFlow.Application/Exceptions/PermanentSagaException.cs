namespace SagaFlow.Application.Exceptions;

public sealed class PermanentSagaException : Exception
{
    public PermanentSagaException(string message)
        : base(message)
    {
    }

    public PermanentSagaException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
