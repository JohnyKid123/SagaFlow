namespace SagaFlow.Domain.Exceptions;

public sealed class DuplicateIdempotencyKeyException : SagaDomainException
{
    public DuplicateIdempotencyKeyException(string idempotencyKey)
        : base($"A saga with idempotency key '{idempotencyKey}' already exists.")
    {
        IdempotencyKey = idempotencyKey;
    }

    public string IdempotencyKey { get; }
}
