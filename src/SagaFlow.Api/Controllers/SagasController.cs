using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SagaFlow.Api.Contracts;
using SagaFlow.Api.Mapping;
using SagaFlow.Application.Abstractions;
using SagaFlow.Domain.Enums;

namespace SagaFlow.Api.Controllers;

[ApiController]
[Route("api/sagas")]
public sealed class SagasController : ControllerBase
{
    private readonly ISagaOrchestrator _orchestrator;
    private readonly ISagaStore _store;

    public SagasController(ISagaOrchestrator orchestrator, ISagaStore store)
    {
        _orchestrator = orchestrator;
        _store = store;
    }

    [HttpPost]
    [ProducesResponseType(typeof(SagaResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(SagaResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SagaResponse>> Start(
        [FromBody] StartSagaRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.DefinitionName))
        {
            return ValidationProblem("definitionName is required.");
        }

        var idempotencyKey = Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            var existing = await _store.FindByIdempotencyKeyAsync(idempotencyKey.Trim(), cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null)
            {
                return Ok(SagaMapper.ToResponse(existing));
            }
        }

        var started = await _orchestrator.StartAsync(
            new StartSagaCommand
            {
                DefinitionName = request.DefinitionName,
                InputJson = SagaMapper.ToJson(request.Input),
                IdempotencyKey = idempotencyKey,
                ProcessImmediately = true
            },
            cancellationToken).ConfigureAwait(false);

        var response = SagaMapper.ToResponse(started);
        return CreatedAtAction(nameof(GetById), new { id = started.Id }, response);
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SagaResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SagaResponse>>> List(
        [FromQuery] SagaStatus? status,
        [FromQuery] string? definitionName,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 50,
        CancellationToken cancellationToken = default)
    {
        var items = await _store.ListAsync(
            new SagaListQuery
            {
                Status = status,
                DefinitionName = definitionName,
                Skip = skip,
                Take = take
            },
            cancellationToken).ConfigureAwait(false);

        return Ok(items.Select(SagaMapper.ToResponse).ToArray());
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(SagaResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SagaResponse>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var saga = await _orchestrator.GetRequiredAsync(id, cancellationToken).ConfigureAwait(false);
        return Ok(SagaMapper.ToResponse(saga));
    }

    [HttpGet("{id:guid}/timeline")]
    [ProducesResponseType(typeof(TimelineResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<TimelineResponse>> Timeline(Guid id, CancellationToken cancellationToken)
    {
        var saga = await _orchestrator.GetRequiredAsync(id, cancellationToken).ConfigureAwait(false);
        return Ok(SagaMapper.ToTimeline(saga));
    }

    [HttpPost("{id:guid}/resume")]
    [ProducesResponseType(typeof(SagaResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SagaResponse>> Resume(
        Guid id,
        [FromBody] ResumeSagaRequest? request,
        CancellationToken cancellationToken)
    {
        string? inputJson = null;
        if (request?.Input is { } input && input.ValueKind is not JsonValueKind.Undefined and not JsonValueKind.Null)
        {
            inputJson = input.GetRawText();
        }

        var saga = await _orchestrator.ResumeAsync(
            id,
            new ResumeSagaCommand
            {
                InputJson = inputJson,
                ClearFaults = request?.ClearFaults ?? false
            },
            cancellationToken).ConfigureAwait(false);

        return Ok(SagaMapper.ToResponse(saga));
    }

    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(SagaResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<SagaResponse>> Cancel(Guid id, CancellationToken cancellationToken)
    {
        var saga = await _orchestrator.CancelAsync(id, cancellationToken).ConfigureAwait(false);
        return Ok(SagaMapper.ToResponse(saga));
    }
}
