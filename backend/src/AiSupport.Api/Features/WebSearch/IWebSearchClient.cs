namespace AiSupport.Api.Features.WebSearch;

// One search hit: where it is, and the engine's short preview of it.
public sealed record WebSearchResult(string Url, string Title, string Snippet);

// "Search the web for X, but only on these sites." An interface so integration tests can swap in a fake: tests must
// never depend on the internet.
public interface IWebSearchClient
{
    // allowedDomains: e.g. ["samsung.com", "dell.com"]; a result counts if its host IS the domain or a subdomain of it
    // ("www.samsung.com", "news.samsung.com"). Results from anywhere else are dropped, even if an engine returns them.
    // Throws WebSearchUnavailableException when the search engine can't be reached.
    Task<IReadOnlyList<WebSearchResult>> SearchAsync(
        string query, IReadOnlyCollection<string> allowedDomains, CancellationToken cancellationToken);
}

public sealed class WebSearchUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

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
