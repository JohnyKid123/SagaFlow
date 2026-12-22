namespace SagaFlow.Domain.Exceptions;

public sealed class SagaConcurrencyException : SagaDomainException
{
    public SagaConcurrencyException(Guid sagaId, int expectedVersion)
        : base($"Saga '{sagaId}' was modified concurrently. Expected version {expectedVersion}.")
    {
        SagaId = sagaId;
        ExpectedVersion = expectedVersion;
    }

    public Guid SagaId { get; }

    public int ExpectedVersion { get; }
}
