using SagaFlow.Application.Abstractions;

namespace SagaFlow.Infrastructure.Time;

public sealed class TaskDelay : IDelay
{
    public Task Delay(TimeSpan delay, CancellationToken cancellationToken) =>
        Task.Delay(delay, cancellationToken);
}
