namespace AiSupport.Api.Domain;

// Text rules shared by entities: trim first, THEN check lengths. Checking the raw value would let
// "  X  " (5 characters) pass a 2-character minimum although the meaningful value is just "X".
internal static class DomainText
{
    // Required text: trimmed, non-empty, within [minLength, maxLength].
    public static string Required(string? value, string field, string label, int maxLength, int minLength = 1)
    {
        var trimmed = value?.Trim() ?? "";
        if (trimmed.Length == 0)
            throw new DomainValidationException(field, $"{label} is required.");
        if (trimmed.Length < minLength || trimmed.Length > maxLength)
            throw new DomainValidationException(field, LengthMessage(label, minLength, maxLength));
        return trimmed;
    }

    // Optional text: blank → null (so "no description" is stored one way), otherwise trimmed and within maxLength.
    public static string? Optional(string? value, string field, string label, int maxLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;
        if (trimmed.Length > maxLength)
            throw new DomainValidationException(field, $"{label} can be at most {maxLength} characters.");
        return trimmed;
    }

    public static string LengthMessage(string label, int minLength, int maxLength) =>
        minLength <= 1
            ? $"{label} can be at most {maxLength} characters."
            : $"{label} must be between {minLength} and {maxLength} characters.";
}
