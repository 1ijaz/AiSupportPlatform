using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Common.Errors;

// Catches ANY exception that escapes a controller/service and turns it into a consistent
// ProblemDetails JSON response (RFC 9457): { type, title, status, detail, traceId }.
//
// Why centralise this?
// • Controllers stay clean: no try/catch in every action.
// • The frontend's httpClient can rely on ONE error shape and show `detail` or `title`.
// • We control what leaks: stack traces and internal messages are shown only in Development.
//   This matters later because AI exceptions may contain prompts or document text.
//
// Later chunks add specific mappings here (e.g. "Ollama not reachable" → 503 Service Unavailable).
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    IHostEnvironment environment,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        // The client disconnected (closed the tab, pressed "Stop", or an AbortController fired).
        // Not a server error, so don't log it as one. 499 is the conventional "client closed request" code.
        // This becomes common once we stream AI responses that users can cancel.
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation("Request {Method} {Path} was cancelled by the client.",
                httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = 499;
            return true;
        }

        // Structured logging: {Method} and {Path} become searchable fields, not just text.
        logger.LogError(exception, "Unhandled exception for {Method} {Path}",
            httpContext.Request.Method, httpContext.Request.Path);

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;

        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "An unexpected error occurred.",
            Detail = environment.IsDevelopment()
                ? exception.Message
                : "Please try again later. If the problem persists, contact support with the trace id.",
        };

        // IProblemDetailsService writes the JSON and applies our global customisations
        // (e.g. adding "traceId", which links this response to the log entry above).
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }
}
