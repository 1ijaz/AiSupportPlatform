using System.Net;
using System.Net.Http.Json;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.Chat;
using AiSupport.Api.Features.PublicChat;
using AiSupport.Api.Features.Store;
using AiSupport.Api.Features.Tools;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace AiSupport.IntegrationTests.Tools;

// 9.1: store data + the first tool. The fake model calls a tool when a message contains "[tool:NAME {args}]" and the
// tool was offered; FunctionInvokingChatClient (the real one) runs it, and the fake then answers "Tool result: <json>".
public sealed class ProductToolTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    private static string Unique(string text) => $"{text} #{Guid.NewGuid():N}";

    private async Task<(HttpClient Owner, Guid BusinessId)> OwnerAsync(string business, bool sampleData)
    {
        var auth = await api.RegisterAsync(business);
        var owner = api.CreateClient(auth.AccessToken);
        if (sampleData)
            Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync("/api/store/sample-data", null, _ct)).StatusCode);
        return (owner, auth.User.BusinessId);
    }

    private async Task<string> AskPlaygroundAsync(HttpClient owner, Guid assistantId, string message)
    {
        var response = await owner.PostAsJsonAsync($"/api/assistants/{assistantId}/playground/chat",
            new PlaygroundChatRequest([new ChatTurn("user", message)]), _ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlaygroundChatResponse>(_ct))!.Reply;
    }

    private async Task<ProductSearchResult> SearchAsync(Guid businessId, string query)
    {
        await using var scope = api.CreateTenantScope(businessId);
        return await scope.ServiceProvider.GetRequiredService<ProductTools>().SearchAsync(query, _ct);
    }

    [Fact]
    public async Task Sample_store_data_loads_once_per_business_and_can_be_removed()
    {
        var (owner, _) = await OwnerAsync("Sample Shoes", sampleData: true);
        using var _ = owner;
        var (other, __) = await OwnerAsync("Empty Shoes", sampleData: false);
        using var ___ = other;

        var products = await owner.GetFromJsonAsync<List<ProductResponse>>("/api/store/products", _ct);
        Assert.Equal(SampleStoreData.Products().Count, products!.Count);
        Assert.Contains(products, p => p is { Sku: "SS-TR2", Name: "Trail Runner 2", Price: 129.00m, Currency: "USD" });
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync("/api/store/sample-data", null, _ct)).StatusCode);
        Assert.Empty((await other.GetFromJsonAsync<List<ProductResponse>>("/api/store/products", _ct))!);   // tenant-filtered

        Assert.Equal(HttpStatusCode.NoContent, (await owner.DeleteAsync("/api/store/data", _ct)).StatusCode);
        Assert.Empty((await owner.GetFromJsonAsync<List<ProductResponse>>("/api/store/products", _ct))!);
        Assert.Equal(HttpStatusCode.NoContent, (await owner.PostAsync("/api/store/sample-data", null, _ct)).StatusCode);
    }

    [Fact]
    public async Task Without_store_data_no_tools_are_offered()
    {
        var (owner, _) = await OwnerAsync("No Tools Shoes", sampleData: false);
        using var _ = owner;
        var assistantId = await owner.CreateAssistantAsync();
        var question = Unique("""How much is the Trail Runner? [tool:search_products {"query":"trail runner"}]""");

        var reply = await AskPlaygroundAsync(owner, assistantId, question);

        Assert.Equal($"Echo: {question}", reply);   // the fake couldn't call a tool that wasn't offered
        Assert.Empty(api.FakeChat.OfferedTools[question]);
        Assert.DoesNotContain("Tools:", api.FakeChat.Requests[question][0].Text);
    }

    [Fact]
    public async Task The_model_can_look_up_products_and_answers_from_the_result()
    {
        var (owner, _) = await OwnerAsync("Tool Shoes", sampleData: true);
        using var _ = owner;
        var assistantId = await owner.CreateAssistantAsync();
        var question = Unique("""How much is the Trail Runner? [tool:search_products {"query":"trail runner"}]""");

        var reply = await AskPlaygroundAsync(owner, assistantId, question);

        Assert.Equal([ToolNames.SearchProducts], api.FakeChat.OfferedTools[question]);
        Assert.Contains("Tools:", api.FakeChat.Requests[question][0].Text);   // the prompt explains how to use them
        var result = Assert.Single(api.FakeChat.ToolResults[question]);
        Assert.Contains("Trail Runner 2", result);
        Assert.Contains("129.00 USD", result);
        Assert.Contains("in stock", result);
        Assert.DoesNotContain("24", result);   // the exact stock count is business information
        Assert.StartsWith("Tool result:", reply);
    }

    [Fact]
    public async Task Repeating_the_same_call_in_one_request_doesnt_run_the_tool_again()
    {
        var (owner, _) = await OwnerAsync("Repeat Shoes", sampleData: true);
        using var _ = owner;
        var assistantId = await owner.CreateAssistantAsync();
        var question = Unique("""Socks? [repeat] [tool:search_products {"query":"socks"}]""");

        await AskPlaygroundAsync(owner, assistantId, question);

        var results = api.FakeChat.ToolResults[question];
        Assert.Equal(2, results.Count);
        Assert.Contains("Performance Running Socks", results[0]);
        Assert.Equal(AssistantChatService.RepeatedCallResult, results[1]);
    }

    [Fact]
    public async Task Customers_get_tool_answers_in_the_public_chat()
    {
        var (owner, _) = await OwnerAsync("Public Tool Shoes", sampleData: true);
        using var _ = owner;
        var created = await owner.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Helper", null, "Hi", "Be brief.", true), _ct);
        var assistant = (await created.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!;
        using var anonymous = api.CreateClient();
        var question = Unique("""Is the Race Flat Pro available? [tool:search_products {"query":"race flat"}]""");

        var response = await anonymous.PostAsJsonAsync($"/api/public/assistants/{assistant.PublicKey}/chat/stream",
            new PublicChatRequest(question), _ct);

        response.EnsureSuccessStatusCode();
        var events = (await response.Content.ReadAsStringAsync(_ct)).Split('\n')
            .Where(line => line.StartsWith("data: ", StringComparison.Ordinal))
            .Select(line => System.Text.Json.JsonDocument.Parse(line["data: ".Length..]).RootElement)
            .ToList();
        var answer = string.Concat(events.Where(e => e.GetProperty("type").GetString() == "delta")
            .Select(e => e.GetProperty("text").GetString()));
        Assert.StartsWith("Tool result:", answer);
        Assert.Contains("Race Flat Pro", answer);
        Assert.Contains("out of stock", answer);
        Assert.Equal("done", events[^1].GetProperty("type").GetString());
    }

    [Fact]
    public async Task Search_sees_only_this_businesss_products_ranks_by_name_and_hides_stock_counts()
    {
        var (owner, businessId) = await OwnerAsync("Search Shoes", sampleData: true);
        using var _ = owner;
        var (other, otherBusinessId) = await OwnerAsync("Other Search Shoes", sampleData: false);
        using var __ = other;

        var trail = await SearchAsync(businessId, "trail runner");
        Assert.Equal("Trail Runner 2", trail.Products[0].Name);   // name matches rank first
        Assert.Equal(("129.00 USD", "in stock"), (trail.Products[0].Price, trail.Products[0].Availability));

        Assert.Equal("low stock (only a few left)", (await SearchAsync(businessId, "Cloud Walker")).Products[0].Availability);
        Assert.Equal("out of stock", (await SearchAsync(businessId, "SS-RCE")).Products[0].Availability);
        Assert.InRange((await SearchAsync(businessId, "running shoe sizes socks")).Products.Count, 1, ProductTools.MaxResults);

        var none = await SearchAsync(businessId, "skateboard");
        Assert.Empty(none.Products);
        Assert.NotNull(none.Note);
        Assert.NotNull((await SearchAsync(businessId, " ? ")).Note);

        Assert.Empty((await SearchAsync(otherBusinessId, "trail runner")).Products);   // another tenant sees nothing
    }
}
