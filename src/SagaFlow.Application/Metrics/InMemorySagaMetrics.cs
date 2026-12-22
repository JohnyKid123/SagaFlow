using SagaFlow.Application.Abstractions;
using SagaFlow.Domain.Enums;

namespace SagaFlow.Application.Metrics;

public sealed class InMemorySagaMetrics : ISagaMetrics
{
    private long _started;
    private long _completed;
    private long _compensated;
    private long _faulted;
    private long _stepsSucceeded;
    private long _stepsFailed;
    private long _retries;
    private long _compensationsStarted;
    private long _recoveries;
    private long _resumes;

    public void SagaStarted(string definitionName) => Interlocked.Increment(ref _started);

    public void SagaCompleted(string definitionName, SagaStatus status)
    {
        switch (status)
        {
            case SagaStatus.Completed:
                Interlocked.Increment(ref _completed);
                break;
            case SagaStatus.Compensated:
                Interlocked.Increment(ref _compensated);
                break;
            case SagaStatus.Faulted:
                Interlocked.Increment(ref _faulted);
                break;
        }
    }

    public void StepSucceeded(string definitionName, string stepName, bool compensation) =>
        Interlocked.Increment(ref _stepsSucceeded);

    public void StepFailed(string definitionName, string stepName, bool compensation) =>
        Interlocked.Increment(ref _stepsFailed);

    public void StepRetried(string definitionName, string stepName) =>
        Interlocked.Increment(ref _retries);

    public void CompensationStarted(string definitionName) =>
        Interlocked.Increment(ref _compensationsStarted);

    public void RecoveryRun(int recovered) => Interlocked.Add(ref _recoveries, recovered);

    public void ResumeRequested() => Interlocked.Increment(ref _resumes);

    public SagaMetricsSnapshot Snapshot() => new()
    {
        SagasStarted = Interlocked.Read(ref _started),
        SagasCompleted = Interlocked.Read(ref _completed),
        SagasCompensated = Interlocked.Read(ref _compensated),
        SagasFaulted = Interlocked.Read(ref _faulted),
        StepsSucceeded = Interlocked.Read(ref _stepsSucceeded),
        StepsFailed = Interlocked.Read(ref _stepsFailed),
        StepRetries = Interlocked.Read(ref _retries),
        CompensationsStarted = Interlocked.Read(ref _compensationsStarted),
        Recoveries = Interlocked.Read(ref _recoveries),
        Resumes = Interlocked.Read(ref _resumes)
    };
}
