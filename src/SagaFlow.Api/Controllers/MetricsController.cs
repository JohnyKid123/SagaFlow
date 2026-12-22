using Microsoft.AspNetCore.Mvc;
using SagaFlow.Application.Abstractions;
using SagaFlow.Infrastructure.Metrics;

namespace SagaFlow.Api.Controllers;

[ApiController]
public sealed class MetricsController : ControllerBase
{
    private readonly ISagaMetrics _metrics;

    public MetricsController(ISagaMetrics metrics)
    {
        _metrics = metrics;
    }

    [HttpGet("/metrics")]
    [Produces("text/plain")]
    public IActionResult Prometheus()
    {
        var body = PrometheusFormatter.Format(_metrics.Snapshot());
        return Content(body, "text/plain; version=0.0.4; charset=utf-8");
    }

    [HttpGet("/metrics/json")]
    [Produces("application/json")]
    public ActionResult<SagaMetricsSnapshot> Json() => Ok(_metrics.Snapshot());
}
