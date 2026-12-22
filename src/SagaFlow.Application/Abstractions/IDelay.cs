namespace SagaFlow.Application.Abstractions;

public interface IDelay
{
    Task Delay(TimeSpan delay, CancellationToken cancellationToken);
}
