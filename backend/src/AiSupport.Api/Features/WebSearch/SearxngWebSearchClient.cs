using AiSupport.Api.Domain;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.Features.WebSearch;

// Talks to SearXNG's JSON API: GET /search?q=...&format=json. (JSON output must be switched on in SearXNG's settings,
// see infra/searxng/settings.yml; by default SearXNG only serves HTML and answers 403 to format=json.)
//
// Restricting to allowed domains, in two steps:
//   1. One ordinary search for the question; the results from the allowed websites are kept. For popular products the
//      big sites (gsmarena.com, samsung.com...) are usually among them, and it costs ONE request to the engines.
//   2. Only if that gives fewer than MinResultsFromBroadSearch, each allowed domain gets its own "site:example.com"
//      query, in parallel. (Engines don't support "site:a OR site:b".) Measured live: sending one query per website
//      for every question got the engines to block this machine within an hour (CAPTCHA, "too many requests").
// Results are merged round-robin (the best hit from each list first). Engines sometimes ignore "site:", so every
// result is ALSO checked against the allow-list.
public sealed class SearxngWebSearchClient(
    HttpClient http, IOptions<WebSearchSettings> options, ILogger<SearxngWebSearchClient> logger) : IWebSearchClient
{
    public const string HttpClientName = "searxng";

    private readonly WebSearchSettings _settings = options.Value;

    public async Task<IReadOnlyList<WebSearchResult>> SearchAsync(
        string query, IReadOnlyCollection<string> allowedDomains, CancellationToken cancellationToken)
    {
        if (allowedDomains.Count == 0)
            return [];

        // 1. One ordinary search.
        var broad = await QueryAsync(query, cancellationToken);
        var fromBroad = Merge([broad ?? []], allowedDomains);
        if (fromBroad.Count >= _settings.MinResultsFromBroadSearch)
            return fromBroad;

        // 2. Not enough: one site: query per allowed website.
        var domains = allowedDomains.Take(_settings.MaxDomainsPerSearch).ToList();
        var perDomain = await Task.WhenAll(domains.Select(domain => QueryAsync($"{query} site:{domain}", cancellationToken)));

        // Every query failed (not "no results": FAILED) → the engine itself is the problem.
        if (broad is null && perDomain.All(r => r is null))
            throw new WebSearchUnavailableException("The web search service is not reachable.");

        return Merge([broad ?? [], .. perDomain.Select(r => r ?? [])], allowedDomains);
    }

    // Round-robin over the lists (only allowed, not yet seen results), up to MaxResults.
    private List<WebSearchResult> Merge(List<List<WebSearchResult>> lists, IReadOnlyCollection<string> allowedDomains)
    {
        var allowed = lists.Select(l => l.Where(hit => WebDomains.IsAllowed(hit.Url, allowedDomains)).ToList()).ToList();
        var merged = new List<WebSearchResult>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var rank = 0; merged.Count < _settings.MaxResults && allowed.Any(l => rank < l.Count); rank++)
        {
            foreach (var list in allowed)
            {
                if (rank < list.Count && merged.Count < _settings.MaxResults && seen.Add(list[rank].Url.TrimEnd('/')))
                    merged.Add(list[rank]);
            }
        }
        return merged;
    }

    // null = this query failed; [] = it worked but found nothing.
    private async Task<List<WebSearchResult>?> QueryAsync(string query, CancellationToken cancellationToken)
    {
        var url = $"search?q={Uri.EscapeDataString(query)}&format=json&language={Uri.EscapeDataString(_settings.Language)}&safesearch=1";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(_settings.SearchTimeoutSeconds));
            var response = await http.GetFromJsonAsync<SearxngResponse>(url, timeout.Token);
            // SearXNG answers 200 even when the engines behind it refused (CAPTCHA, "too many requests", timeout).
            // No results + refusals = the search didn't happen, which is not the same as "nothing exists".
            if (response?.Results is not { Count: > 0 } && response?.UnresponsiveEngines is { Count: > 0 } refused)
            {
                logger.LogWarning("SearXNG engines didn't answer: {Engines}",
                    string.Join("; ", refused.Select(e => string.Join(": ", e))));
                return null;
            }
            return [.. (response?.Results ?? [])
                .Where(r => !string.IsNullOrWhiteSpace(r.Url))
                .Select(r => new WebSearchResult(r.Url!, Clean(r.Title, 200), Clean(r.Content, 400)))];
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
            && ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "SearXNG query failed");
            return null;
        }
    }

    private static string Clean(string? text, int max)
    {
        var value = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return value.Length <= max ? value : value[..max] + "…";
    }

    private sealed class SearxngResponse
    {
        [JsonPropertyName("results")]
        public List<SearxngResult>? Results { get; init; }

        // [["duckduckgo", "CAPTCHA"], ["google", "timeout"]]
        [JsonPropertyName("unresponsive_engines")]
        public List<List<string>>? UnresponsiveEngines { get; init; }
    }

    private sealed class SearxngResult
    {
        [JsonPropertyName("url")]
        public string? Url { get; init; }

        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("content")]
        public string? Content { get; init; }
    }
}
