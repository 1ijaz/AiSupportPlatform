namespace AiSupport.Api.Common.Security;

// 12.2: response headers that tell the BROWSER to be stricter with our responses. The API only returns JSON, server-sent
// events and ProblemDetails, so it can be strict: nothing it sends should ever be rendered as a page, framed, or guessed.
//
//   X-Content-Type-Options: nosniff     don't "guess" a different type (e.g. treat JSON that contains <script> as HTML)
//   X-Frame-Options: DENY               never show a response inside a frame (clickjacking); old browsers
//   Content-Security-Policy             default-src 'none' = a response rendered by mistake can load or run nothing;
//                                       frame-ancestors 'none' = the modern version of X-Frame-Options
//   Referrer-Policy: no-referrer        don't leak our URLs (they contain ids) to other sites
//   Cross-Origin-Resource-Policy        other sites can't embed our responses with <img>/<script> tags
//
// The Development-only tools with their own HTML pages (Scalar at /scalar, Hangfire at /hangfire) need scripts and styles,
// so they're skipped. The React app's own headers are set by whatever serves its static files (see docs/SECURITY.md).
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    private static readonly string[] HtmlToolPrefixes = ["/scalar", "/hangfire"];

    public Task InvokeAsync(HttpContext context)
    {
        // Set the headers right before the response starts, so they're there for EVERY response, including ones that
        // are produced later by the exception handler, status-code pages or the rate limiter.
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";
            if (!IsHtmlTool(context.Request.Path))
            {
                headers.XFrameOptions = "DENY";
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                headers["Cross-Origin-Resource-Policy"] = "same-origin";
            }
            return Task.CompletedTask;
        });
        return next(context);
    }

    private static bool IsHtmlTool(PathString path) =>
        HtmlToolPrefixes.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));
}
