using SagaFlow.Domain.Enums;
using SagaFlow.Domain.StateMachine;

namespace SagaFlow.Domain.Entities;

/// <summary>
/// Durable saga execution. <see cref="Version"/> is the optimistic concurrency token.
/// </summary>
public sealed class SagaInstance
{
    public Guid Id { get; set; }

    public string DefinitionName { get; set; } = string.Empty;

    public int DefinitionVersion { get; set; } = 1;

    public SagaStatus Status { get; set; } = SagaStatus.Pending;

    public int CurrentStepIndex { get; set; }

    public int CompensationStepIndex { get; set; } = -1;

    public string InputJson { get; set; } = "{}";

    public string? OutputJson { get; set; }

    public string? Error { get; set; }

    public string? IdempotencyKey { get; set; }

    public int Version { get; set; } = 1;

    public bool CancelRequested { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public DateTimeOffset? LeaseExpiresAt { get; set; }

    public string? LeaseOwner { get; set; }

    public List<StepExecutionRecord> Steps { get; set; } = [];

    public static SagaInstance Create(
        string definitionName,
        int definitionVersion,
        string inputJson,
        string? idempotencyKey,
        DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(definitionName);
        ArgumentNullException.ThrowIfNull(inputJson);

        return new SagaInstance
        {
            Id = Guid.NewGuid(),
            DefinitionName = definitionName,
            DefinitionVersion = definitionVersion,
            Status = SagaStatus.Pending,
            CurrentStepIndex = 0,
            CompensationStepIndex = -1,
            InputJson = inputJson,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(),
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    public void TransitionTo(SagaStatus next, DateTimeOffset now)
    {
        SagaStateMachine.EnsureCanTransition(Status, next);
        Status = next;
        UpdatedAt = now;

        if (next == SagaStatus.Running && StartedAt is null)
        {
            StartedAt = now;
        }

        if (SagaStateMachine.IsTerminal(next) || next == SagaStatus.Faulted)
        {
            CompletedAt = next == SagaStatus.Faulted ? CompletedAt : now;
            LeaseExpiresAt = null;
            LeaseOwner = null;
            NextAttemptAt = null;
        }
    }

    public void Touch(DateTimeOffset now) => UpdatedAt = now;

    public void AcquireLease(string owner, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        LeaseOwner = owner;
        LeaseExpiresAt = expiresAt;
        UpdatedAt = now;
    }

    public void ReleaseLease(DateTimeOffset now)
    {
        LeaseOwner = null;
        LeaseExpiresAt = null;
        UpdatedAt = now;
    }

    public bool IsLeaseExpired(DateTimeOffset now) =>
        LeaseExpiresAt is null || LeaseExpiresAt <= now;

    public StepExecutionRecord? FindStep(int stepIndex, StepDirection direction) =>
        Steps.FirstOrDefault(s => s.StepIndex == stepIndex && s.Direction == direction);
}
