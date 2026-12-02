using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Common.Errors;

public static class ProblemDetailsResponses
{
    // IProblemDetailsService only writes when the request's Accept header allows JSON. A browser asking
    // the streaming endpoint for "text/event-stream" doesn't, so TryWriteAsync returns false, and without
    // this fallback the handler chain ends in an empty 500 (found by the Chunk 4.7 browser test).
    // An error body the client didn't ask for beats a wrong status code, so we write it anyway.
    public static async ValueTask<bool> WriteAsync(
        IProblemDetailsService problemDetailsService, HttpContext httpContext, ProblemDetails problem, Exception exception)
    {
        if (await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problem,
                Exception = exception,
            }))
        {
            return true;
        }

        problem.Extensions["traceId"] = System.Diagnostics.Activity.Current?.Id ?? httpContext.TraceIdentifier;
        await httpContext.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null,
            "application/problem+json");
        return true;
    }
}
