using SagaFlow.Domain.Enums;

namespace SagaFlow.Domain.Entities;

/// <summary>
/// Durable checkpoint for a single forward or compensation step attempt sequence.
/// </summary>
public sealed class StepExecutionRecord
{
    public Guid Id { get; set; }

    public Guid SagaInstanceId { get; set; }

    public int StepIndex { get; set; }

    public string StepName { get; set; } = string.Empty;

    public StepDirection Direction { get; set; }

    public StepExecutionStatus Status { get; set; } = StepExecutionStatus.Pending;

    public int AttemptCount { get; set; }

    public string IdempotencyKey { get; set; } = string.Empty;

    public string? InputJson { get; set; }

    public string? OutputJson { get; set; }

    public string? Error { get; set; }

    public long DurationMs { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public static string CreateIdempotencyKey(Guid sagaId, int stepIndex, string stepName, StepDirection direction)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepName);
        var suffix = direction == StepDirection.Forward ? "forward" : "compensate";
        return $"{sagaId:N}:{stepIndex}:{stepName}:{suffix}";
    }

    public static StepExecutionRecord Create(
        Guid sagaInstanceId,
        int stepIndex,
        string stepName,
        StepDirection direction,
        string? inputJson,
        DateTimeOffset now)
    {
        return new StepExecutionRecord
        {
            Id = Guid.NewGuid(),
            SagaInstanceId = sagaInstanceId,
            StepIndex = stepIndex,
            StepName = stepName,
            Direction = direction,
            Status = StepExecutionStatus.Pending,
            IdempotencyKey = CreateIdempotencyKey(sagaInstanceId, stepIndex, stepName, direction),
            InputJson = inputJson,
            CreatedAt = now,
            UpdatedAt = now
        };
    }
}
