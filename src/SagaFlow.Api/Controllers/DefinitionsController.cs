using Microsoft.AspNetCore.Mvc;
using SagaFlow.Api.Contracts;
using SagaFlow.Api.Mapping;
using SagaFlow.Application.Abstractions;

namespace SagaFlow.Api.Controllers;

[ApiController]
[Route("api/definitions")]
public sealed class DefinitionsController : ControllerBase
{
    private readonly ISagaDefinitionRegistry _registry;

    public DefinitionsController(ISagaDefinitionRegistry registry)
    {
        _registry = registry;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<DefinitionResponse>), StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<DefinitionResponse>> List()
    {
        var definitions = _registry.ListBlueprints().Select(SagaMapper.ToDefinition).ToArray();
        return Ok(definitions);
    }
}
