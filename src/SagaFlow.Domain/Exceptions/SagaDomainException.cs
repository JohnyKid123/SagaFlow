namespace SagaFlow.Domain.Exceptions;

public class SagaDomainException : Exception
{
    public SagaDomainException(string message)
        : base(message)
    {
    }

    public SagaDomainException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
