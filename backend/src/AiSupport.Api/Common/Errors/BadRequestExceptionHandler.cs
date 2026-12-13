using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Common.Errors;

// 12.2: the SERVER rejected the request itself, e.g. a body larger than Kestrel's MaxRequestBodySize (413) or a malformed
// request. Kestrel throws BadHttpRequestException with the right status code while the body is being read; without this
// handler it would become a 500 and an error log, as if our code had crashed.
public sealed class BadRequestExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException badRequest)
            return false;

        httpContext.Response.StatusCode = badRequest.StatusCode;
        return await ProblemDetailsResponses.WriteAsync(problemDetailsService, httpContext,
            new ProblemDetails
            {
                Status = badRequest.StatusCode,
                Title = badRequest.StatusCode == StatusCodes.Status413PayloadTooLarge ? "Request too large" : "Bad request",
            },
            exception);
    }
}
