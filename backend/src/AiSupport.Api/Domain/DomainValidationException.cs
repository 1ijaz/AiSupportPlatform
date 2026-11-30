namespace AiSupport.Api.Domain;

// Thrown by entities when asked to hold invalid data (an INVARIANT would be broken).
// Field = the request field it maps to ("Name"), so the API can return it as a normal
// 400 ValidationProblemDetails that the frontend shows next to the right input.
public sealed class DomainValidationException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
