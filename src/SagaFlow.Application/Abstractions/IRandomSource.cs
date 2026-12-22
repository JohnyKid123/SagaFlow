namespace SagaFlow.Application.Abstractions;

public interface IRandomSource
{
    /// <summary>
    /// Returns a sample in the inclusive range [0, 1].
    /// </summary>
    double NextUnit();
}
