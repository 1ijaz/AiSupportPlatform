using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Tools;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.IntegrationTests.Tools;

// Phase 13: the search_web tool, end to end through the customer chat, with a fake search engine and fake pages.
public sealed class WebSearchToolTests(ApiFactory api)
{
    private static readonly JsonSerializerOptions Json = KnowledgeBaseHelpers.Json;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private static string Search(string query) => $$"""[tool:search_web {"query":"{{query}}"}]""";

    // A made-up manufacturer site per test (tests share one fake web).
    private static string NewDomain() => $"maker-{Guid.NewGuid():N}"[..20] + ".example";

    private static string ProductHtml(string name, string price, string currency, string spec) => $$$"""
        <html><head><title>{{{name}}} | Maker</title>
        <script type="application/ld+json">
        {"@type":"Product","name":"{{{name}}}","brand":{"name":"Maker"},
         "offers":{"@type":"Offer","price":"{{{price}}}","priceCurrency":"{{{currency}}}","availability":"https://schema.org/InStock"}}
        </script></head>
        <body><nav>Home Phones Laptops</nav><main><h1>{{{name}}}</h1>
        <p>The {{{name}}} has {{{spec}}}.</p><p>Unrelated paragraph about our company history and values.</p></main></body></html>
        """;

    private async Task<(HttpClient Owner, Guid BusinessId, AssistantResponse Assistant)> SetupAsync(
        string business, bool canSearchWeb, params string[] domains)
    {
        var auth = await api.RegisterAsync(business);
        var owner = api.CreateClient(auth.AccessToken);
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Gadget Helper", null, "Hi", "Be brief.", true, CanSearchWeb: canSearchWeb, WebSearchDomains: domains), _ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (owner, auth.User.BusinessId, (await created.Content.ReadFromJsonAsync<AssistantResponse>(Json, _ct))!);
    }

    private async Task<(Guid Id, string Text, IReadOnlyList<JsonElement> Events)> CustomerAsync(AssistantResponse assistant, string message)
    {
        using var anonymous = api.CreateClient();
        var response = await anonymous.PostAsJsonAsync($"/api/public/assistants/{assistant.PublicKey}/chat/stream",
            new PublicChatRequest(message, null, null), _ct);
        response.EnsureSuccessStatusCode();
        var events = (await response.Content.ReadAsStringAsync(_ct)).Split('\n')
            .Where(l => l.StartsWith("data: ", StringComparison.Ordinal))
            .Select(l => JsonDocument.Parse(l["data: ".Length..]).RootElement)
            .ToList();
        var text = string.Concat(events.Where(e => e.GetProperty("type").GetString() == "delta").Select(e => e.GetProperty("text").GetString()));
        return (events[0].GetProperty("conversationId").GetGuid(), text, events);
    }

    // ── Settings ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Websites_are_normalised_and_returned()
    {
        var (owner, _, assistant) = await SetupAsync("Web Settings", true, "https://www.Samsung.com/uk/", "dell.com", "DELL.com");
        using var _ = owner;

        Assert.True(assistant.CanSearchWeb);
        Assert.Equal(["samsung.com", "dell.com"], assistant.WebSearchDomains);
        var reloaded = await owner.GetFromJsonAsync<AssistantResponse>($"/api/assistants/{assistant.Id}", Json, _ct);
        Assert.Equal(["samsung.com", "dell.com"], reloaded!.WebSearchDomains);
    }

    [Theory]
    [InlineData(true, new string[0], "Add at least one website")]
    [InlineData(true, new[] { "localhost" }, "is not a website domain")]
    [InlineData(false, new[] { "not a domain" }, "is not a website domain")]
    [InlineData(true, new[] { "a.com", "b.com", "c.com", "d.com", "e.com", "f.com", "g.com", "h.com", "i.com", "j.com", "k.com" }, "at most 10")]
    public async Task Invalid_website_settings_are_refused(bool canSearchWeb, string[] domains, string message)
    {
        var auth = await api.RegisterAsync("Web Invalid");
        using var owner = api.CreateClient(auth.AccessToken);

        var response = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Gadget Helper", null, "Hi", "Be brief.", true, CanSearchWeb: canSearchWeb, WebSearchDomains: domains), _ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(message, await response.Content.ReadAsStringAsync(_ct));
    }

    [Fact]
    public async Task The_tool_is_offered_only_when_switched_on()
    {
        var domain = NewDomain();
        var (owner, _, off) = await SetupAsync("Web Off", false, domain);   // a list alone doesn't switch it on
        using var _ = owner;
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("On", null, "Hi", "Be brief.", true, CanSearchWeb: true, WebSearchDomains: [domain]), _ct);
        var on = (await created.Content.ReadFromJsonAsync<AssistantResponse>(Json, _ct))!;

        var offMessage = Unique("Hello");
        var onMessage = Unique("Hello");
        await CustomerAsync(off, offMessage);
        await CustomerAsync(on, onMessage);

        Assert.DoesNotContain(ToolNames.SearchWeb, api.FakeChat.OfferedTools[offMessage]);
        Assert.Contains(ToolNames.SearchWeb, api.FakeChat.OfferedTools[onMessage]);
    }

    // ── The tool ────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_search_reads_the_pages_and_returns_prices_passages_and_links()
    {
        var domain = NewDomain();
        var other = NewDomain();
        api.FakeWeb.Add($"https://www.{domain}/zeta-phone-9", "Zeta Phone 9",
            ProductHtml("Zeta Phone 9", "499.00", "USD", "a 6.7 inch screen and a 5000 mAh battery"));
        api.FakeWeb.Add($"https://shop.{domain}/zeta-phone-9-case", "Zeta Phone 9 case",
            ProductHtml("Zeta Phone 9 Case", "19.99", "usd", "a soft-touch finish"));
        api.FakeWeb.Add($"https://www.{other}/zeta-phone-9", "Elsewhere", ProductHtml("Zeta Phone 9", "1.00", "USD", "nothing"));
        var (owner, businessId, assistant) = await SetupAsync("Web Shop", true, domain);
        using var _ = owner;
        var message = Unique($"How much is the Zeta Phone 9? {Search("Zeta Phone 9 price")}");

        var (conversationId, _, events) = await CustomerAsync(assistant, message);

        // Searched only the assistant's own websites (set on the server; the model only chose the words).
        var searched = api.FakeWeb.Searches.Single(s => s.Query == "Zeta Phone 9 price" && s.Domains.Contains(domain));
        Assert.Equal([domain], searched.Domains);
        Assert.DoesNotContain(api.FakeWeb.Fetches, url => url.Contains(other, StringComparison.Ordinal));

        var result = JsonDocument.Parse(Assert.Single(api.FakeChat.ToolResults[message])).RootElement;
        var sources = result.GetProperty("sources").EnumerateArray().ToList();
        Assert.Equal(2, sources.Count);
        var phone = sources.Single(s => s.GetProperty("url").GetString() == $"https://www.{domain}/zeta-phone-9");
        Assert.Equal($"www.{domain}", phone.GetProperty("website").GetString());
        Assert.Contains("price 499.00 USD", phone.GetProperty("products")[0].GetString());
        Assert.Contains("in stock", phone.GetProperty("products")[0].GetString());
        Assert.Contains(sources, s => s.GetProperty("products")[0].GetString()!.Contains("19.99 USD"));   // currency upper-cased
        var passages = result.GetProperty("passages").EnumerateArray().Select(p => p.GetProperty("text").GetString()).ToList();
        Assert.Contains(passages, p => p!.Contains("5000 mAh battery"));
        Assert.DoesNotContain(passages, p => p!.Contains("Home Phones Laptops"));   // menus removed
        Assert.Contains("Prices: only from 'products'", result.GetProperty("note").GetString());
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2} UTC$", result.GetProperty("readAt").GetString());

        // The customer saw a label, and the call is audited.
        Assert.Contains(events, e => e.GetProperty("type").GetString() == "tool" && e.GetProperty("text").GetString() == "Searching the web");
        await using var scoped = api.CreateDbContext(businessId);
        var audit = await scoped.Db.ToolCalls.SingleAsync(t => t.ConversationId == conversationId, _ct);
        Assert.Equal((ToolNames.SearchWeb, ToolCallOutcome.Succeeded), (audit.ToolName, audit.Outcome));
        Assert.Equal("2 of 2 page(s) read for \"Zeta Phone 9 price\"", audit.Summary);
    }

    [Fact]
    public async Task The_same_search_soon_after_is_answered_from_the_cache_per_business()
    {
        var domain = NewDomain();
        api.FakeWeb.Add($"https://www.{domain}/omega-laptop", "Omega Laptop", ProductHtml("Omega Laptop", "899.00", "EUR", "16 GB of memory"));
        var (owner, businessId, assistant) = await SetupAsync("Web Cache", true, domain);
        using var _ = owner;
        var (other, _, otherAssistant) = await SetupAsync("Web Cache Other", true, domain);
        using var __ = other;

        var (first, _, _) = await CustomerAsync(assistant, Unique($"Omega? {Search("Omega Laptop specs")}"));
        var (second, _, _) = await CustomerAsync(assistant, Unique($"Omega again? {Search("Omega Laptop specs")}"));
        await CustomerAsync(otherAssistant, Unique($"Omega? {Search("Omega Laptop specs")}"));

        // Two searches in total: one per business (the cache is never shared between businesses).
        Assert.Equal(2, api.FakeWeb.Searches.Count(s => s.Query == "Omega Laptop specs" && s.Domains.Contains(domain)));
        await using var scoped = api.CreateDbContext(businessId);
        var summaries = await scoped.Db.ToolCalls.Where(t => t.ConversationId == first || t.ConversationId == second)
            .OrderBy(t => t.CreatedAtUtc).Select(t => t.Summary).ToListAsync(_ct);
        Assert.Equal(["1 of 1 page(s) read for \"Omega Laptop specs\"", "1 of 1 page(s) read for \"Omega Laptop specs\" (cached)"], summaries);
    }

    [Fact]
    public async Task Nothing_found_and_search_down_are_told_honestly()
    {
        var domain = NewDomain();
        var (owner, businessId, assistant) = await SetupAsync("Web Empty", true, domain);
        using var _ = owner;

        var nothing = Unique($"Do you have the Nonexistent X? {Search("Nonexistent X")}");
        await CustomerAsync(assistant, nothing);
        Assert.Contains("Nothing found on " + domain, Assert.Single(api.FakeChat.ToolResults[nothing]));

        var failing = $"Zeta price {Guid.NewGuid():N}";
        api.FakeWeb.FailingQueries[failing] = true;
        var down = Unique($"Price of the Zeta? {Search(failing)}");
        var (conversationId, _, _) = await CustomerAsync(assistant, down);
        Assert.Contains("not available right now", Assert.Single(api.FakeChat.ToolResults[down]));
        await using var scoped = api.CreateDbContext(businessId);
        var audit = await scoped.Db.ToolCalls.SingleAsync(t => t.ConversationId == conversationId, _ct);
        Assert.Equal((ToolCallOutcome.Failed, "Web search unavailable"), (audit.Outcome, audit.Summary));
    }
}
