using AiSupport.Api.Common.Errors;
using Microsoft.AspNetCore.Http;

namespace AiSupport.UnitTests.Security;

// 12.2: a body over Kestrel's limit must be answered 413, not logged and answered as a 500 crash.
public sealed class BadRequestExceptionHandlerTests
{
    private sealed class RecordingProblemDetailsService : IProblemDetailsService
    {
        public ProblemDetailsContext? Written { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Written = context;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            Written = context;
            return ValueTask.FromResult(true);
        }
    }

    [Fact]
    public async Task A_too_large_body_becomes_413()
    {
        var problems = new RecordingProblemDetailsService();
        var context = new DefaultHttpContext();

        var handled = await new BadRequestExceptionHandler(problems).TryHandleAsync(context,
            new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);
        Assert.Equal("Request too large", problems.Written!.ProblemDetails.Title);
    }

    [Fact]
    public async Task Other_exceptions_are_left_to_the_next_handler()
    {
        var problems = new RecordingProblemDetailsService();

        var handled = await new BadRequestExceptionHandler(problems).TryHandleAsync(new DefaultHttpContext(),
            new InvalidOperationException("boom"), CancellationToken.None);

        Assert.False(handled);
        Assert.Null(problems.Written);
    }
}
