namespace SagaFlow.Application.Exceptions;

public sealed class SagaConflictException : Exception
{
    public SagaConflictException(string message)
        : base(message)
    {
    }
}
