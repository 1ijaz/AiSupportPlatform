using System.ComponentModel.DataAnnotations;

namespace AiSupport.Api.Features.WebSearch;

// Phase 13: live web search. Bound from the "WebSearch" section of appsettings.json.
//
// The search engine is SearXNG, a free, open-source METASEARCH engine running locally in Docker (docker-compose.yml):
// it forwards a query to several public search engines and merges their results, and it has a JSON API. No API key,
// no account, no cost; the only traffic leaving the machine is the searches and the pages the assistant reads.
public sealed class WebSearchSettings
{
    public const string SectionName = "WebSearch";

    // SearXNG's address (the container listens on 8080; docker-compose maps it to 8888 on localhost only).
    [Required]
    public Uri SearxngEndpoint { get; init; } = new("http://localhost:8888");

    // Results collected per search, from all domains (after filtering to the allowed domains). The tool then ranks
    // them by the question's words and reads the best PagesToRead, so a bigger pool means better picks.
    [Range(1, 50)]
    public int MaxResults { get; init; } = 20;

    // If the ordinary search already finds this many results on the allowed websites, the per-website "site:" searches
    // are skipped (faster, and far fewer requests to the engines, which block heavy users).
    [Range(1, 20)]
    public int MinResultsFromBroadSearch { get; init; } = 2;

    // How many of the allowed domains are searched at once (one "site:" query per domain, in parallel; engines don't
    // support "site:a OR site:b"). Equal to the most an assistant may have (Assistant.MaxWebSearchDomains), so every
    // allowed website is searched.
    [Range(1, 10)]
    public int MaxDomainsPerSearch { get; init; } = 10;

    // Language hint for the engines ("en", "en-US", "all", ...).
    [Required]
    public string Language { get; init; } = "en";

    [Range(1, 60)]
    public int SearchTimeoutSeconds { get; init; } = 10;

    // ── Reading the pages (13.2) ──
    // How many of the search results are opened and read per search (in parallel).
    [Range(1, 6)]
    public int PagesToRead { get; init; } = 3;

    [Range(1, 60)]
    public int PageTimeoutSeconds { get; init; } = 6;   // the slowest page holds up the answer

    // A page bigger than this is cut off (product pages are usually 100-800 KB of HTML).
    [Range(10_000, 10_000_000)]
    public int MaxPageBytes { get; init; } = 2_000_000;

    // Sent with every request, so site owners can see (and block) who is reading. Also the name robots.txt rules match.
    [Required]
    public string UserAgent { get; init; } = "Mozilla/5.0 (compatible; AiSupportBot/1.0; customer support assistant)";

    // The product token robots.txt groups are matched against (besides "*").
    [Required]
    public string RobotsToken { get; init; } = "AiSupportBot";

    public bool RespectRobotsTxt { get; init; } = true;

    // ── Using the pages (13.3) ──
    // Identical searches within this time reuse the earlier result instead of searching and reading again.
    [Range(0, 1440)]
    public int CacheMinutes { get; init; } = 30;

    // Passages (chunks of the pages' text) handed to the model per search, chosen by the question's words and specs.
    [Range(1, 10)]
    public int PassagesPerSearch { get; init; } = 3;
}
