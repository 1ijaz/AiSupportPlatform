using AiSupport.Api.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Common.Errors;

// Turns a DomainValidationException (an entity refused invalid data) into the SAME 400 response that
// [ApiController] model validation produces:
//   { "title": "One or more validation errors occurred.", "status": 400, "errors": { "Name": ["..."] } }
// so the frontend handles both kinds of validation error identically.
//
// Exception handlers run in REGISTRATION ORDER until one returns true; this one is registered before
// GlobalExceptionHandler and returns false for every other exception.
public sealed class DomainValidationExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not DomainValidationException validation)
            return false;

        // Bad input, not a server fault: no error log, and the message is safe to show (we wrote it).
        httpContext.Response.StatusCode = StatusCodes.Status400BadRequest;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = new ValidationProblemDetails(
                new Dictionary<string, string[]> { [validation.Field] = [validation.Message] })
            {
                Status = StatusCodes.Status400BadRequest,
            },
            Exception = exception,
        });
    }
}
