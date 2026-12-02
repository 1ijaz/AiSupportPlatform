namespace AiSupport.Api.AI;

// The AI model couldn't produce an answer: server not running, model not downloaded, timeout...
// Provider-neutral on purpose: feature code catches THIS, never OllamaSharp's or HttpClient's exceptions,
// so switching to another provider doesn't ripple through the app. Returned to clients as 503.
public sealed class AiUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
