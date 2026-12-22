using System.Text.Json;
using SagaFlow.Api.Contracts;
using SagaFlow.Application.Serialization;
using SagaFlow.Domain.Entities;
using SagaFlow.Domain.Models;

namespace SagaFlow.Api.Mapping;

internal static class SagaMapper
{
    public static SagaResponse ToResponse(SagaInstance instance) => new()
    {
        Id = instance.Id,
        DefinitionName = instance.DefinitionName,
        DefinitionVersion = instance.DefinitionVersion,
        Status = instance.Status,
        CurrentStepIndex = instance.CurrentStepIndex,
        CompensationStepIndex = instance.CompensationStepIndex,
        Input = Parse(instance.InputJson),
        Output = string.IsNullOrWhiteSpace(instance.OutputJson) ? null : Parse(instance.OutputJson),
        Error = instance.Error,
        IdempotencyKey = instance.IdempotencyKey,
        Version = instance.Version,
        CancelRequested = instance.CancelRequested,
        CreatedAt = instance.CreatedAt,
        UpdatedAt = instance.UpdatedAt,
        StartedAt = instance.StartedAt,
        CompletedAt = instance.CompletedAt,
        Steps = instance.Steps
            .OrderBy(s => s.CreatedAt)
            .ThenBy(s => s.StepIndex)
            .Select(ToStep)
            .ToArray()
    };

    public static TimelineResponse ToTimeline(SagaInstance instance)
    {
        var events = new List<TimelineEvent>
        {
            new()
            {
                At = instance.CreatedAt,
                Kind = "saga.created",
                StepName = instance.DefinitionName,
                Status = Domain.Enums.StepExecutionStatus.Pending
            }
        };

        if (instance.StartedAt is { } started)
        {
            events.Add(new TimelineEvent
            {
                At = started,
                Kind = "saga.started",
                StepName = instance.DefinitionName,
                Status = Domain.Enums.StepExecutionStatus.Running
            });
        }

        foreach (var step in instance.Steps.OrderBy(s => s.StartedAt ?? s.CreatedAt).ThenBy(s => s.Direction))
        {
            events.Add(new TimelineEvent
            {
                At = step.CompletedAt ?? step.StartedAt ?? step.UpdatedAt,
                Kind = step.Direction == Domain.Enums.StepDirection.Compensation ? "step.compensation" : "step.forward",
                StepName = step.StepName,
                Direction = step.Direction,
                Status = step.Status,
                AttemptCount = step.AttemptCount,
                Error = step.Error,
                DurationMs = step.DurationMs
            });
        }

        if (instance.CompletedAt is { } completed)
        {
            events.Add(new TimelineEvent
            {
                At = completed,
                Kind = $"saga.{instance.Status.ToString().ToLowerInvariant()}",
                StepName = instance.DefinitionName,
                Error = instance.Error
            });
        }

        return new TimelineResponse
        {
            SagaId = instance.Id,
            Status = instance.Status,
            Events = events.OrderBy(e => e.At).ToArray()
        };
    }

    public static DefinitionResponse ToDefinition(SagaDefinitionBlueprint blueprint) => new()
    {
        Name = blueprint.Name,
        Version = blueprint.Version,
        Description = blueprint.Description,
        Steps = blueprint.Steps.Select(s => new DefinitionStepResponse
        {
            Name = s.Name,
            ActionHandler = s.ActionHandler,
            CompensationHandler = s.CompensationHandler,
            TimeoutSeconds = s.Timeout.TotalSeconds,
            MaxRetries = s.MaxRetries,
            InitialDelayMs = s.Backoff.InitialDelay.TotalMilliseconds,
            MaxDelayMs = s.Backoff.MaxDelay.TotalMilliseconds,
            Multiplier = s.Backoff.Multiplier,
            JitterFactor = s.Backoff.JitterFactor
        }).ToArray()
    };

    public static string ToJson(JsonElement element) =>
        element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? "{}"
            : element.GetRawText();

    private static StepResponse ToStep(StepExecutionRecord step) => new()
    {
        Id = step.Id,
        StepIndex = step.StepIndex,
        StepName = step.StepName,
        Direction = step.Direction,
        Status = step.Status,
        AttemptCount = step.AttemptCount,
        IdempotencyKey = step.IdempotencyKey,
        Input = string.IsNullOrWhiteSpace(step.InputJson) ? null : Parse(step.InputJson),
        Output = string.IsNullOrWhiteSpace(step.OutputJson) ? null : Parse(step.OutputJson),
        Error = step.Error,
        DurationMs = step.DurationMs,
        CreatedAt = step.CreatedAt,
        UpdatedAt = step.UpdatedAt,
        StartedAt = step.StartedAt,
        CompletedAt = step.CompletedAt
    };

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return document.RootElement.Clone();
    }
}
