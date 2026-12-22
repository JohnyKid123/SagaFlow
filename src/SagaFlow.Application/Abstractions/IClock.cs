namespace SagaFlow.Application.Abstractions;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
