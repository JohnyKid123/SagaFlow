namespace SagaFlow.Domain.Enums;

/// <summary>
/// Lifecycle states of a saga instance. <see cref="Faulted"/> is the dead-letter (DLQ) state.
/// </summary>
public enum SagaStatus
{
    Pending = 0,
    Running = 1,
    Compensating = 2,
    Completed = 3,
    Compensated = 4,
    Faulted = 5
}
