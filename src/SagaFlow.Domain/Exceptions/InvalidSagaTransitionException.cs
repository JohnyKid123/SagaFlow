using SagaFlow.Domain.Enums;

namespace SagaFlow.Domain.Exceptions;

public sealed class InvalidSagaTransitionException : SagaDomainException
{
    public InvalidSagaTransitionException(SagaStatus from, SagaStatus to)
        : base($"Cannot transition saga from {from} to {to}.")
    {
        From = from;
        To = to;
    }

    public SagaStatus From { get; }

    public SagaStatus To { get; }
}
