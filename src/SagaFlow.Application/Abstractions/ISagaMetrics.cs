using SagaFlow.Domain.Enums;

namespace SagaFlow.Application.Abstractions;

public interface ISagaMetrics
{
    void SagaStarted(string definitionName);

    void SagaCompleted(string definitionName, SagaStatus status);

    void StepSucceeded(string definitionName, string stepName, bool compensation);

    void StepFailed(string definitionName, string stepName, bool compensation);

    void StepRetried(string definitionName, string stepName);

    void CompensationStarted(string definitionName);

    void RecoveryRun(int recovered);

    void ResumeRequested();

    SagaMetricsSnapshot Snapshot();
}

public sealed class SagaMetricsSnapshot
{
    public long SagasStarted { get; init; }

    public long SagasCompleted { get; init; }

    public long SagasCompensated { get; init; }

    public long SagasFaulted { get; init; }

    public long StepsSucceeded { get; init; }

    public long StepsFailed { get; init; }

    public long StepRetries { get; init; }

    public long CompensationsStarted { get; init; }

    public long Recoveries { get; init; }

    public long Resumes { get; init; }
}
