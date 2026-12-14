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
