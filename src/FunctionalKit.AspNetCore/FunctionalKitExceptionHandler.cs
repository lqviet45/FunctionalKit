using FunctionalKit.Behaviors;
using FunctionalKit.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace FunctionalKit.AspNetCore;

/// <summary>
/// Maps FunctionalKit exceptions to ProblemDetails responses:
/// <see cref="ValidationException"/> to 400, <see cref="CircuitBreakerOpenException"/> to 503.
/// Other exceptions are left to the next handler.
/// </summary>
public sealed class FunctionalKitExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetails;
    private readonly ILogger<FunctionalKitExceptionHandler> _logger;

    public FunctionalKitExceptionHandler(IProblemDetailsService problemDetails, ILogger<FunctionalKitExceptionHandler> logger)
    {
        _problemDetails = problemDetails;
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        ProblemDetails? problem = exception switch
        {
            ValidationException validation => new HttpValidationProblemDetails(
                new Dictionary<string, string[]> { ["request"] = validation.Errors.ToArray() })
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "One or more validation errors occurred."
            },
            CircuitBreakerOpenException => new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service temporarily unavailable",
                Detail = "Too many recent failures; try again shortly."
            },
            _ => null
        };

        if (problem is null)
            return false;

        _logger.LogDebug(exception, "Mapped {ExceptionType} to HTTP {Status}", exception.GetType().Name, problem.Status);
        httpContext.Response.StatusCode = problem.Status!.Value;
        return await _problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception
        }).ConfigureAwait(false);
    }
}
