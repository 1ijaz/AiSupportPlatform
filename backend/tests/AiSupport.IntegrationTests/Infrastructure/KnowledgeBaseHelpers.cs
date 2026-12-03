using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.KnowledgeBase;

namespace AiSupport.IntegrationTests.Infrastructure;

// Upload-and-wait helpers for tests that need Ready documents (processed by the real Hangfire worker).
public static class KnowledgeBaseHelpers
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static async Task<Guid> CreateAssistantAsync(this HttpClient client, string name = "Helper")
    {
        var created = await client.PostAsJsonAsync("/api/assistants", new AssistantRequest(name, null, "Hi", "Be brief.", false));
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<AssistantResponse>())!.Id;
    }

    public static async Task<DocumentResponse> UploadTextAsync(this HttpClient client, Guid assistantId, string fileName, string text)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(TestFiles.Txt(text));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(file, "file", fileName);
        var response = await client.PostAsync($"/api/assistants/{assistantId}/documents", form);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DocumentResponse>(Json))!;
    }

    // Uploads, then polls the list (like the UI) until the background job finishes; asserts it became Ready.
    public static async Task<DocumentResponse> UploadReadyAsync(this HttpClient client, Guid assistantId, string fileName, string text)
    {
        var uploaded = await client.UploadTextAsync(assistantId, fileName, text);
        var timer = Stopwatch.StartNew();
        while (true)
        {
            var list = await client.GetFromJsonAsync<List<DocumentResponse>>($"/api/assistants/{assistantId}/documents", Json);
            var document = list!.Single(d => d.Id == uploaded.Id);
            if (document.Status == DocumentStatus.Ready)
                return document;
            if (document.Status == DocumentStatus.Failed)
                Assert.Fail($"'{fileName}' failed: {document.Error}");
            if (timer.Elapsed > TimeSpan.FromSeconds(30))
                Assert.Fail($"'{fileName}' still '{document.Status}' after 30 s.");
            await Task.Delay(200);
        }
    }
}
