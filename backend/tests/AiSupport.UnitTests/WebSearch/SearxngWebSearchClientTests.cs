using System.Net;
using System.Text;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.WebSearch;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AiSupport.UnitTests.WebSearch;

public sealed class SearxngWebSearchClientTests
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // Answers each query from a function of the query text; records the queries.
    private sealed class FakeSearxng(Func<string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Queries { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = Uri.UnescapeDataString(request.RequestUri!.Query.Split('&')[0]["?q=".Length..]);
            lock (Queries)
                Queries.Add(query);
            return Task.FromResult(answer(query));
        }
    }

    private static HttpResponseMessage Json(params (string Url, string Title)[] results) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(
            "{\"results\":[" + string.Join(',', results.Select(r => $"{{\"url\":\"{r.Url}\",\"title\":\"{r.Title}\",\"content\":\"  Some \\n preview  \"}}")) + "]}",
            Encoding.UTF8, "application/json"),
    };

    private static SearxngWebSearchClient Client(FakeSearxng handler, int maxResults = 6) => new(
        new HttpClient(handler) { BaseAddress = new Uri("http://searxng.test/") },
        Options.Create(new WebSearchSettings { MaxResults = maxResults }),
        NullLogger<SearxngWebSearchClient>.Instance);

    [Fact]
    public async Task One_ordinary_search_is_enough_when_it_finds_the_allowed_websites()
    {
        var handler = new FakeSearxng(_ => Json(
            ("https://www.amazon.com/a55", "Elsewhere"),
            ("https://www.gsmarena.com/a55", "A55 specs"),
            ("https://www.samsung.com/a55", "A55")));

        var results = await Client(handler).SearchAsync("galaxy a55 specs", ["samsung.com", "gsmarena.com", "dell.com"], _ct);

        Assert.Equal(["galaxy a55 specs"], handler.Queries);   // no per-site searches
        Assert.Equal(["https://www.gsmarena.com/a55", "https://www.samsung.com/a55"], results.Select(r => r.Url));
        Assert.Equal("Some preview", results[0].Snippet);   // whitespace collapsed
    }

    [Fact]
    public async Task Too_few_results_mean_one_site_query_per_domain_and_results_are_interleaved()
    {
        var handler = new FakeSearxng(q => q.Contains("site:samsung.com")
            ? Json(("https://www.samsung.com/a55", "A55"), ("https://www.samsung.com/a35", "A35"))
            : Json(("https://www.dell.com/xps", "XPS")));

        var results = await Client(handler).SearchAsync("galaxy a55 price", ["samsung.com", "dell.com"], _ct);

        Assert.Equal(["galaxy a55 price", "galaxy a55 price site:dell.com", "galaxy a55 price site:samsung.com"],
            handler.Queries.Order());
        Assert.Equal(["https://www.dell.com/xps", "https://www.samsung.com/a55", "https://www.samsung.com/a35"],
            results.Select(r => r.Url));
    }

    [Fact]
    public async Task Engines_that_refused_are_an_outage_not_an_empty_result()
    {
        // What SearXNG answers when DuckDuckGo shows a CAPTCHA and Google is rate-limited: 200, no results.
        var blocked = new FakeSearxng(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                "{\"results\":[],\"unresponsive_engines\":[[\"duckduckgo\",\"CAPTCHA\"],[\"google\",\"too many requests\"]]}",
                Encoding.UTF8, "application/json"),
        });
        await Assert.ThrowsAsync<WebSearchUnavailableException>(() => Client(blocked).SearchAsync("a55", ["samsung.com"], _ct));

        var nothing = new FakeSearxng(_ => Json());
        Assert.Empty(await Client(nothing).SearchAsync("a55", ["samsung.com"], _ct));
    }

    [Fact]
    public async Task Results_outside_the_allowed_domains_are_dropped_and_duplicates_removed()
    {
        var handler = new FakeSearxng(_ => Json(
            ("https://www.samsung.com/a55", "A55"),
            ("https://samsung.com.evil.example/a55", "Look-alike"),
            ("https://reviews.example/samsung-a55", "Elsewhere"),
            ("https://www.samsung.com/a55/", "Duplicate")));

        var results = await Client(handler).SearchAsync("a55", ["samsung.com"], _ct);

        Assert.Equal("https://www.samsung.com/a55", Assert.Single(results).Url);
    }

    [Fact]
    public async Task No_allowed_domains_means_no_search()
    {
        var handler = new FakeSearxng(_ => Json());

        Assert.Empty(await Client(handler).SearchAsync("a55", [], _ct));
        Assert.Empty(handler.Queries);
    }

    [Fact]
    public async Task An_unreachable_engine_is_reported_but_one_failing_domain_is_not()
    {
        var down = new FakeSearxng(_ => throw new HttpRequestException("connection refused"));
        await Assert.ThrowsAsync<WebSearchUnavailableException>(() => Client(down).SearchAsync("a55", ["samsung.com"], _ct));

        var halfDown = new FakeSearxng(q => q.Contains("dell")
            ? new HttpResponseMessage(HttpStatusCode.Forbidden)
            : Json(("https://www.samsung.com/a55", "A55")));
        var results = await Client(halfDown).SearchAsync("a55", ["samsung.com", "dell.com"], _ct);
        Assert.Single(results);
    }

    [Theory]
    [InlineData("samsung.com", "samsung.com")]
    [InlineData("https://www.Samsung.com/uk/phones/", "samsung.com")]
    [InlineData("  dell.com  ", "dell.com")]
    [InlineData("shop.lenovo.com", "shop.lenovo.com")]
    [InlineData("localhost", null)]
    [InlineData("192.168.1.10", null)]
    [InlineData("not a domain", null)]
    [InlineData("", null)]
    public void Domains_are_normalized(string input, string? expected) => Assert.Equal(expected, WebDomains.Normalize(input));

    [Theory]
    [InlineData("https://www.samsung.com/a55", true)]
    [InlineData("http://news.samsung.com/x", true)]
    [InlineData("https://samsung.com", true)]
    [InlineData("https://notsamsung.com/a55", false)]
    [InlineData("https://samsung.com.evil.example/", false)]
    [InlineData("ftp://samsung.com/file", false)]
    public void Only_the_domain_and_its_subdomains_are_allowed(string url, bool allowed) =>
        Assert.Equal(allowed, WebDomains.IsAllowed(url, ["samsung.com"]));
}
