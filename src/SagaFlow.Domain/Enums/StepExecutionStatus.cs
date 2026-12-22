namespace SagaFlow.Domain.Enums;

public enum StepExecutionStatus
{
    Pending = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3,
    Compensating = 4,
    Compensated = 5,
    CompensationFailed = 6,
    Skipped = 7
}
