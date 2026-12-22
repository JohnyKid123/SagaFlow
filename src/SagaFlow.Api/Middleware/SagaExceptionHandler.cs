using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SagaFlow.Application.Exceptions;
using SagaFlow.Domain.Exceptions;

namespace SagaFlow.Api.Middleware;

public sealed class SagaExceptionHandler : IExceptionHandler
{
    private readonly ILogger<SagaExceptionHandler> _logger;
    private readonly IProblemDetailsService _problemDetails;

    public SagaExceptionHandler(ILogger<SagaExceptionHandler> logger, IProblemDetailsService problemDetails)
    {
        _logger = logger;
        _problemDetails = problemDetails;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            SagaNotFoundException => (StatusCodes.Status404NotFound, "Saga not found"),
            UnknownSagaDefinitionException => (StatusCodes.Status400BadRequest, "Unknown saga definition"),
            SagaConflictException => (StatusCodes.Status409Conflict, "Saga conflict"),
            SagaConcurrencyException => (StatusCodes.Status409Conflict, "Concurrency conflict"),
            InvalidSagaTransitionException => (StatusCodes.Status409Conflict, "Invalid saga transition"),
            DuplicateIdempotencyKeyException => (StatusCodes.Status409Conflict, "Duplicate idempotency key"),
            ArgumentException => (StatusCodes.Status400BadRequest, "Invalid request"),
            _ => (StatusCodes.Status500InternalServerError, "Unexpected error")
        };

        if (status >= 500)
        {
            _logger.LogError(exception, "Unhandled exception while processing {Path}", httpContext.Request.Path);
        }
        else
        {
            _logger.LogWarning(exception, "{Title} while processing {Path}", title, httpContext.Request.Path);
        }

        httpContext.Response.StatusCode = status;
        return await _problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Detail = exception.Message,
                Type = $"https://httpstatuses.io/{status}"
            }
        }).ConfigureAwait(false);
    }
}
