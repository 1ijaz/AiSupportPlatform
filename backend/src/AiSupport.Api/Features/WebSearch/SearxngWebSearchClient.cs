using AiSupport.Api.Domain;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace AiSupport.Api.Features.WebSearch;

// Talks to SearXNG's JSON API: GET /search?q=...&format=json. (JSON output must be switched on in SearXNG's settings,
// see infra/searxng/settings.yml; by default SearXNG only serves HTML and answers 403 to format=json.)
//
// Restricting to allowed domains: engines understand "site:example.com", so each allowed domain gets its own query,
// run in parallel, and the results are merged round-robin (the best hit from each site first). Engines sometimes ignore
// "site:", so every result is ALSO checked against the allow-list afterwards.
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

        var domains = allowedDomains.Take(_settings.MaxDomainsPerSearch).ToList();
        var perDomain = await Task.WhenAll(domains.Select(domain => QueryAsync($"{query} site:{domain}", cancellationToken)));

        // Every query failed (not "no results": FAILED) → the engine itself is the problem.
        if (perDomain.All(r => r is null))
            throw new WebSearchUnavailableException("The web search service is not reachable.");

        var merged = new List<WebSearchResult>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lists = perDomain.Select(r => r ?? []).ToList();
        for (var rank = 0; merged.Count < _settings.MaxResults && lists.Any(l => rank < l.Count); rank++)
        {
            foreach (var list in lists)
            {
                if (rank >= list.Count || merged.Count >= _settings.MaxResults)
                    continue;
                var hit = list[rank];
                if (WebDomains.IsAllowed(hit.Url, allowedDomains) && seen.Add(hit.Url.TrimEnd('/')))
                    merged.Add(hit);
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
