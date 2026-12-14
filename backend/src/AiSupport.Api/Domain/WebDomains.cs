namespace AiSupport.Api.Domain;

// Website domains a business lets an assistant search (Phase 13). In Domain because the Assistant entity validates its list
// with it, and the web search code filters results with it.
public static class WebDomains
{
    // Normalises what a business types ("https://www.Samsung.com/uk/", "samsung.com") to a bare host ("samsung.com").
    // Returns null for anything that isn't a plausible public domain name.
    public static string? Normalize(string input)
    {
        var text = input.Trim().ToLowerInvariant();
        if (text.Length == 0)
            return null;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.HostNameType != UriHostNameType.Dns)
            return null;
        var host = uri.Host.TrimEnd('.');
        if (host.StartsWith("www.", StringComparison.Ordinal))
            host = host[4..];
        // At least "name.tld"; no "localhost", no single labels.
        return host.Contains('.', StringComparison.Ordinal) && host.Length <= 253 ? host : null;
    }

    public static bool IsAllowed(string url, IReadOnlyCollection<string> allowedDomains)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return false;
        var host = uri.Host.ToLowerInvariant().TrimEnd('.');
        return allowedDomains.Any(domain =>
            host == domain || host.EndsWith("." + domain, StringComparison.Ordinal));
    }
}
