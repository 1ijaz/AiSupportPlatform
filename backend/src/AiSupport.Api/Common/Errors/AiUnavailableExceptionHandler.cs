using AiSupport.Api.AI;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Common.Errors;

// AI not available (server down, model missing, timeout) → 503 Service Unavailable.
// 503 tells the client "temporary; try again later", which is exactly the situation with a local model
// that isn't running. The message is ours (AiUnavailableException), so it's safe to show, and the UI can
// tell this apart from real server bugs (500).
public sealed class AiUnavailableExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<AiUnavailableExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not AiUnavailableException unavailable)
            return false;

        // Warning, not Error: an operational problem (start Ollama), not a code defect.
        logger.LogWarning(exception, "AI unavailable for {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return await ProblemDetailsResponses.WriteAsync(problemDetailsService, httpContext, new ProblemDetails
        {
            Status = StatusCodes.Status503ServiceUnavailable,
            Title = "AI service unavailable",
            Detail = unavailable.Message,
        }, exception);
    }
}
