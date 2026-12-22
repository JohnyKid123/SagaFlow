using System.Text.Json;
using SagaFlow.Domain.Enums;

namespace SagaFlow.Api.Contracts;

public sealed class StartSagaRequest
{
    public string DefinitionName { get; set; } = "OrderFulfillment";

    public JsonElement Input { get; set; }
}

public sealed class ResumeSagaRequest
{
    public JsonElement? Input { get; set; }

    public bool ClearFaults { get; set; }
}

public sealed class SagaResponse
{
    public Guid Id { get; set; }

    public string DefinitionName { get; set; } = string.Empty;

    public int DefinitionVersion { get; set; }

    public SagaStatus Status { get; set; }

    public int CurrentStepIndex { get; set; }

    public int CompensationStepIndex { get; set; }

    public JsonElement Input { get; set; }

    public JsonElement? Output { get; set; }

    public string? Error { get; set; }

    public string? IdempotencyKey { get; set; }

    public int Version { get; set; }

    public bool CancelRequested { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public IReadOnlyList<StepResponse> Steps { get; set; } = [];
}

public sealed class StepResponse
{
    public Guid Id { get; set; }

    public int StepIndex { get; set; }

    public string StepName { get; set; } = string.Empty;

    public StepDirection Direction { get; set; }

    public StepExecutionStatus Status { get; set; }

    public int AttemptCount { get; set; }

    public string IdempotencyKey { get; set; } = string.Empty;

    public JsonElement? Input { get; set; }

    public JsonElement? Output { get; set; }

    public string? Error { get; set; }

    public long DurationMs { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class TimelineResponse
{
    public Guid SagaId { get; set; }

    public SagaStatus Status { get; set; }

    public IReadOnlyList<TimelineEvent> Events { get; set; } = [];
}

public sealed class TimelineEvent
{
    public DateTimeOffset At { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string StepName { get; set; } = string.Empty;

    public StepDirection Direction { get; set; }

    public StepExecutionStatus Status { get; set; }

    public int AttemptCount { get; set; }

    public string? Error { get; set; }

    public long DurationMs { get; set; }
}

public sealed class DefinitionResponse
{
    public string Name { get; set; } = string.Empty;

    public int Version { get; set; }

    public string? Description { get; set; }

    public IReadOnlyList<DefinitionStepResponse> Steps { get; set; } = [];
}

public sealed class DefinitionStepResponse
{
    public string Name { get; set; } = string.Empty;

    public string ActionHandler { get; set; } = string.Empty;

    public string? CompensationHandler { get; set; }

    public double TimeoutSeconds { get; set; }

    public int MaxRetries { get; set; }

    public double InitialDelayMs { get; set; }

    public double MaxDelayMs { get; set; }

    public double Multiplier { get; set; }

    public double JitterFactor { get; set; }
}
