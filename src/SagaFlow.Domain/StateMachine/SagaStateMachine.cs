using SagaFlow.Domain.Enums;
using SagaFlow.Domain.Exceptions;

namespace SagaFlow.Domain.StateMachine;

public static class SagaStateMachine
{
    private static readonly Dictionary<SagaStatus, HashSet<SagaStatus>> Allowed = new()
    {
        [SagaStatus.Pending] = [SagaStatus.Running, SagaStatus.Compensated, SagaStatus.Faulted],
        [SagaStatus.Running] = [SagaStatus.Completed, SagaStatus.Compensating, SagaStatus.Faulted],
        [SagaStatus.Compensating] = [SagaStatus.Compensated, SagaStatus.Faulted],
        [SagaStatus.Faulted] = [SagaStatus.Running, SagaStatus.Compensating],
        [SagaStatus.Completed] = [],
        [SagaStatus.Compensated] = []
    };

    public static bool IsTerminal(SagaStatus status) =>
        status is SagaStatus.Completed or SagaStatus.Compensated;

    public static bool IsActive(SagaStatus status) =>
        status is SagaStatus.Pending or SagaStatus.Running or SagaStatus.Compensating;

    public static bool CanTransition(SagaStatus from, SagaStatus to) =>
        from == to || (Allowed.TryGetValue(from, out var next) && next.Contains(to));

    public static void EnsureCanTransition(SagaStatus from, SagaStatus to)
    {
        if (!CanTransition(from, to))
        {
            throw new InvalidSagaTransitionException(from, to);
        }
    }

    public static IReadOnlyCollection<SagaStatus> GetAllowedTransitions(SagaStatus from) =>
        Allowed.TryGetValue(from, out var next) ? next : [];
}
