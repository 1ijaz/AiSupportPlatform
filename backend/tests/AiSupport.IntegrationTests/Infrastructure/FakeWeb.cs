using System.Collections.Concurrent;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.WebSearch;

namespace AiSupport.IntegrationTests.Infrastructure;

// Phase 13: tests never touch the internet. The fake search engine answers from a per-test list of pages (URL → title,
// HTML); a query only finds pages whose HTML contains all of its words and whose URL is on an allowed domain, like the
// real client. Every call is recorded, so tests can see WHICH domains the server searched.
public sealed class FakeWeb : IWebSearchClient, IWebPageFetcher
{
    public sealed record Page(string Url, string Title, string Html);

    private readonly ConcurrentDictionary<string, Page> _pages = new();

    public ConcurrentQueue<(string Query, IReadOnlyCollection<string> Domains)> Searches { get; } = new();
    public ConcurrentQueue<string> Fetches { get; } = new();

    // Queries that fail the way an unreachable SearXNG does (per query, so parallel tests don't affect each other).
    public ConcurrentDictionary<string, bool> FailingQueries { get; } = new();

    public void Add(string url, string title, string html) => _pages[url] = new Page(url, title, html);

    public Task<IReadOnlyList<WebSearchResult>> SearchAsync(
        string query, IReadOnlyCollection<string> allowedDomains, CancellationToken cancellationToken)
    {
        Searches.Enqueue((query, allowedDomains));
        if (FailingQueries.ContainsKey(query))
            throw new WebSearchUnavailableException("The web search service is not reachable.");
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 2).ToList();
        IReadOnlyList<WebSearchResult> hits = [.. _pages.Values
            .Where(p => WebDomains.IsAllowed(p.Url, allowedDomains))
            .Where(p => words.Any(w => p.Html.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Url, StringComparer.Ordinal)
            .Select(p => new WebSearchResult(p.Url, p.Title, "preview of " + p.Title))];
        return Task.FromResult(hits);
    }

    public Task<FetchedPage?> FetchAsync(string url, CancellationToken cancellationToken)
    {
        Fetches.Enqueue(url);
        return Task.FromResult(_pages.TryGetValue(url, out var page) ? new FetchedPage(url, page.Html) : null);
    }
}
