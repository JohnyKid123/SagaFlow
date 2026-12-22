using SagaFlow.Application.Abstractions;

namespace SagaFlow.Infrastructure.Time;

public sealed class SystemRandomSource : IRandomSource
{
    public double NextUnit() => Random.Shared.NextDouble();
}
