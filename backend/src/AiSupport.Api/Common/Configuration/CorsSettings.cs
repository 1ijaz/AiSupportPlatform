namespace AiSupport.Api.Common.Configuration;

// OPTIONS PATTERN: a configuration section is bound to a plain C# class.
// Instead of scattering string lookups like configuration["Cors:AllowedOrigins:0"]
// through the code, services ask DI for IOptions<CorsSettings> and get typed values.
//
// We'll reuse this exact pattern for AI settings later, e.g.:
//   "Ai": { "ChatModel": "qwen2.5:3b", "EmbeddingModel": "nomic-embed-text", "Endpoint": "http://localhost:11434" }
// so that switching models is a config change, not a code change.
public sealed class CorsSettings
{
    public const string SectionName = "Cors";

    // Browser origins (scheme + host + port) allowed to call this API from JavaScript.
    // In development the Vite proxy makes calls same-origin, so CORS isn't strictly needed;
    // this policy covers cases like running the built frontend on another port, or an
    // embeddable customer chat widget on a business's website (Phase 7).
    public string[] AllowedOrigins { get; init; } = [];

    // An origin must be exactly "scheme://host[:port]". A trailing slash or path
    // ("http://localhost:5173/") is the #1 CORS misconfiguration: it never matches the
    // browser's Origin header, and the failure only shows up as a vague browser error.
    // Validating at startup turns that into an immediate, explicit error.
    public static bool IsValid(CorsSettings settings) =>
        settings.AllowedOrigins.All(origin =>
            Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && origin == uri.GetLeftPart(UriPartial.Authority));
}
