using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.KnowledgeBase;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace AiSupport.IntegrationTests.KnowledgeBase;

// End to end with the REAL Hangfire server running inside the test host (jobs stored in the test PostgreSQL):
// upload → job queued → worker extracts text → status Ready/Failed, observed by polling like the UI does.
public sealed class DocumentProcessingTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private async Task<(HttpClient Client, Guid AssistantId, Guid BusinessId)> SetupAsync(string business = "Processing Co")
    {
        var owner = await api.RegisterAsync(business);
        var client = api.CreateClient(owner.AccessToken);
        var created = await client.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Helper", null, "Hi", "Be brief.", false), _ct);
        created.EnsureSuccessStatusCode();
        return (client, (await created.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!.Id, owner.User.BusinessId);
    }

    private async Task<DocumentResponse> UploadAsync(HttpClient client, Guid assistantId, string fileName, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        var response = await client.PostAsync($"/api/assistants/{assistantId}/documents", form, _ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DocumentResponse>(Json, _ct))!;
    }

    // Polls the list endpoint until the document reaches a final state (or 30 s pass).
    private async Task<DocumentResponse> WaitUntilProcessedAsync(HttpClient client, Guid assistantId, Guid documentId)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            var list = await client.GetFromJsonAsync<List<DocumentResponse>>($"/api/assistants/{assistantId}/documents", Json, _ct);
            var document = list!.Single(d => d.Id == documentId);
            if (document.Status is DocumentStatus.Ready or DocumentStatus.Failed)
                return document;
            if (timer.Elapsed > TimeSpan.FromSeconds(30))
                Assert.Fail($"Document still '{document.Status}' after 30 s.");
            await Task.Delay(250, _ct);
        }
    }

    private async Task<string?> StoredTextAsync(Guid businessId, Guid documentId)
    {
        await using var scoped = api.CreateDbContext(businessId);
        return await scoped.Db.DocumentContents.Where(c => c.DocumentId == documentId).Select(c => c.Text).SingleOrDefaultAsync(_ct);
    }

    private static byte[] Pdf(params string[] linesPerPage)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var line in linesPerPage)
            builder.AddPage(595, 842).AddText(line, 12, new PdfPoint(50, 780), font);
        return builder.Build();
    }

    // ── Happy paths ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Uploaded_text_file_becomes_ready_with_its_text_stored()
    {
        var (client, assistantId, businessId) = await SetupAsync();
        using var _ = client;

        var uploaded = await UploadAsync(client, assistantId, "faq.txt", TestFiles.Txt("Returns:\r\n\r\n\r\n30 days.  "));
        Assert.Equal(DocumentStatus.Uploaded, uploaded.Status);   // the request didn't wait for extraction

        var processed = await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);

        Assert.Equal(DocumentStatus.Ready, processed.Status);
        Assert.Null(processed.Error);
        Assert.NotNull(processed.ProcessedAtUtc);
        Assert.Equal("Returns:\n\n30 days.", await StoredTextAsync(businessId, uploaded.Id));
        Assert.Equal("Returns:\n\n30 days.".Length, processed.CharacterCount);
    }

    [Fact]
    public async Task Pdf_and_docx_are_extracted_in_the_background()
    {
        var (client, assistantId, businessId) = await SetupAsync();
        using var _ = client;

        var pdf = await UploadAsync(client, assistantId, "policy.pdf", Pdf("Page one: returns.", "Page two: refunds."));
        var docx = await UploadAsync(client, assistantId, "faq.docx",
            TestFiles.Docx("<w:p><w:r><w:t>Do you ship abroad?</w:t></w:r></w:p><w:p><w:r><w:t>Yes, within the EU.</w:t></w:r></w:p>"));

        var pdfDone = await WaitUntilProcessedAsync(client, assistantId, pdf.Id);
        var docxDone = await WaitUntilProcessedAsync(client, assistantId, docx.Id);

        Assert.Equal(DocumentStatus.Ready, pdfDone.Status);
        Assert.Equal(2, pdfDone.PageCount);
        Assert.Contains("Page two: refunds.", await StoredTextAsync(businessId, pdf.Id));
        Assert.Equal(DocumentStatus.Ready, docxDone.Status);
        Assert.Equal("Do you ship abroad?\nYes, within the EU.", await StoredTextAsync(businessId, docx.Id));
    }

    // ── Failures & retry ────────────────────────────────────────────────────

    [Fact]
    public async Task Unreadable_file_ends_as_failed_with_a_reason_and_no_text()
    {
        var (client, assistantId, businessId) = await SetupAsync();
        using var _ = client;

        // Passes the upload check (it starts with %PDF-) but isn't a real PDF.
        var uploaded = await UploadAsync(client, assistantId, "broken.pdf", TestFiles.PdfHeaderOnly());
        var processed = await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);

        Assert.Equal(DocumentStatus.Failed, processed.Status);
        Assert.Contains("damaged", processed.Error);
        Assert.Null(await StoredTextAsync(businessId, uploaded.Id));
    }

    [Fact]
    public async Task Reprocess_queues_again_and_replaces_the_text_instead_of_duplicating_it()
    {
        var (client, assistantId, businessId) = await SetupAsync();
        using var _ = client;
        var uploaded = await UploadAsync(client, assistantId, "faq.txt", TestFiles.Txt("Original text."));
        await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);

        var reprocess = await client.PostAsync($"/api/assistants/{assistantId}/documents/{uploaded.Id}/reprocess", null, _ct);

        Assert.Equal(HttpStatusCode.Accepted, reprocess.StatusCode);
        Assert.Equal(DocumentStatus.Uploaded, (await reprocess.Content.ReadFromJsonAsync<DocumentResponse>(Json, _ct))!.Status);
        var again = await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);
        Assert.Equal(DocumentStatus.Ready, again.Status);
        await using var scoped = api.CreateDbContext(businessId);
        Assert.Equal(1, await scoped.Db.DocumentContents.CountAsync(c => c.DocumentId == uploaded.Id, _ct));
    }

    [Fact]
    public async Task Another_business_cannot_reprocess_my_document()
    {
        var (clientA, assistantA, _) = await SetupAsync("Owner A");
        using var _ = clientA;
        var document = await UploadAsync(clientA, assistantA, "faq.txt", TestFiles.Txt());
        var b = await api.RegisterAsync("Intruder B");
        using var clientB = api.CreateClient(b.AccessToken);

        var response = await clientB.PostAsync($"/api/assistants/{assistantA}/documents/{document.Id}/reprocess", null, _ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ── The job's tenant handling ───────────────────────────────────────────

    [Fact]
    public async Task Extracted_text_belongs_to_the_documents_business_only()
    {
        var (client, assistantId, businessId) = await SetupAsync("Text Owner");
        using var _ = client;
        var uploaded = await UploadAsync(client, assistantId, "faq.txt", TestFiles.Txt("Private policy."));
        await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);
        var other = await api.RegisterAsync("Other Business");

        // The job stamped the text row with the document's business (via RunAs + the write guard)...
        await using var asOwner = api.CreateDbContext(businessId);
        Assert.Equal(businessId, await asOwner.Db.DocumentContents.Where(c => c.DocumentId == uploaded.Id)
            .Select(c => c.BusinessId).SingleAsync(_ct));
        // ...so another business's context can't see it.
        await using var asOther = api.CreateDbContext(other.User.BusinessId);
        Assert.False(await asOther.Db.DocumentContents.AnyAsync(c => c.DocumentId == uploaded.Id, _ct));
    }

    // ── Ingestion: chunks in PostgreSQL + vectors in Qdrant (6.4) ───────────

    private async Task<List<DocumentChunk>> ChunksAsync(Guid businessId, Guid documentId)
    {
        await using var scoped = api.CreateDbContext(businessId);
        return await scoped.Db.DocumentChunks.Where(c => c.DocumentId == documentId).OrderBy(c => c.Index).ToListAsync(_ct);
    }

    private async Task<long> VectorCountAsync(Guid businessId, Guid documentId)
    {
        await using var scope = api.CreateTenantScope(businessId);
        return await scope.ServiceProvider.GetRequiredService<IVectorStore>().CountAsync(documentId, _ct);
    }

    private async Task<IReadOnlyList<VectorSearchHit>> SearchAsync(Guid businessId, string query)
    {
        await using var scope = api.CreateTenantScope(businessId);
        return await scope.ServiceProvider.GetRequiredService<IVectorStore>()
            .SearchAsync(api.FakeEmbeddings.Embed(query), new VectorSearchOptions(null, Limit: 10), _ct);
    }

    // ~5,000 characters in 40 numbered paragraphs: several chunks at the default 1,200-character size.
    private static string LongText(string topic) => string.Join("\n\n", Enumerable.Range(1, 40).Select(i =>
        $"Section {i} about {topic}. This paragraph explains rule number {i} in enough words to take some space."));

    [Fact]
    public async Task A_ready_document_has_matching_chunk_rows_and_vectors()
    {
        var (client, assistantId, businessId) = await SetupAsync("Chunk Co");
        using var _ = client;
        var text = LongText("returns");

        var uploaded = await UploadAsync(client, assistantId, "handbook.txt", TestFiles.Txt(text));
        var processed = await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);

        Assert.Equal(DocumentStatus.Ready, processed.Status);
        var chunks = await ChunksAsync(businessId, uploaded.Id);
        Assert.InRange(chunks.Count, 4, 10);
        Assert.Equal(chunks.Count, processed.ChunkCount);
        Assert.Equal(Enumerable.Range(0, chunks.Count), chunks.Select(c => c.Index));
        Assert.All(chunks, c => Assert.Equal(text.Substring(c.StartOffset, c.Text.Length), c.Text));   // offsets point into the text
        Assert.All(chunks, c => Assert.Equal(businessId, c.BusinessId));
        Assert.Contains(chunks, c => c.Text.Contains("Section 40 about returns."));

        // One vector per chunk, with the chunk's id, embedded as a DOCUMENT (task prefix).
        Assert.Equal(chunks.Count, await VectorCountAsync(businessId, uploaded.Id));
        Assert.Contains("search_document: " + chunks[0].Text, api.FakeEmbeddings.Inputs);
        var hits = await SearchAsync(businessId, "Section 40 about returns rule number 40");
        Assert.Equal(chunks.Single(c => c.Text.Contains("Section 40 about")).Id, hits[0].ChunkId);
        Assert.Equal(assistantId, hits[0].AssistantId);
    }

    [Fact]
    public async Task Reprocessing_replaces_chunks_and_vectors_instead_of_adding_more()
    {
        var (client, assistantId, businessId) = await SetupAsync("Rechunk Co");
        using var _ = client;
        var uploaded = await UploadAsync(client, assistantId, "handbook.txt", TestFiles.Txt(LongText("refunds")));
        await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);
        var before = await ChunksAsync(businessId, uploaded.Id);

        (await client.PostAsync($"/api/assistants/{assistantId}/documents/{uploaded.Id}/reprocess", null, _ct)).EnsureSuccessStatusCode();
        await Task.Delay(100, _ct);
        var again = await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);

        var after = await ChunksAsync(businessId, uploaded.Id);
        Assert.Equal(DocumentStatus.Ready, again.Status);
        Assert.Equal(before.Count, after.Count);
        Assert.Empty(before.Select(c => c.Id).Intersect(after.Select(c => c.Id)));   // brand-new chunk ids
        Assert.Equal(after.Count, await VectorCountAsync(businessId, uploaded.Id));   // old vectors removed
        var hitIds = (await SearchAsync(businessId, "refunds")).Select(h => h.ChunkId).ToHashSet();
        Assert.Subset(after.Select(c => c.Id).ToHashSet(), hitIds);
    }

    [Fact]
    public async Task Embedding_model_unavailable_fails_with_a_retry_hint_and_stores_nothing()
    {
        var (client, assistantId, businessId) = await SetupAsync("No Ollama Co");
        using var _ = client;

        var uploaded = await UploadAsync(client, assistantId, "faq.txt", TestFiles.Txt("[fail] Returns within 30 days."));
        var processed = await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);

        Assert.Equal(DocumentStatus.Failed, processed.Status);
        Assert.Contains("not reachable", processed.Error);
        Assert.Contains("Press Retry", processed.Error);
        Assert.Null(processed.ChunkCount);
        Assert.Empty(await ChunksAsync(businessId, uploaded.Id));
        Assert.Equal(0, await VectorCountAsync(businessId, uploaded.Id));
    }

    [Fact]
    public async Task A_failed_reprocess_removes_the_previous_chunks_and_vectors()
    {
        var (client, assistantId, businessId) = await SetupAsync("Fail Later Co");
        using var _ = client;
        var uploaded = await UploadAsync(client, assistantId, "faq.txt", TestFiles.Txt("Gift cards never expire."));
        Assert.Equal(DocumentStatus.Ready, (await WaitUntilProcessedAsync(client, assistantId, uploaded.Id)).Status);
        Assert.Equal(1, await VectorCountAsync(businessId, uploaded.Id));

        // The stored file now makes embedding fail, as if Ollama went down before the retry.
        await File.WriteAllTextAsync(Path.Combine(api.StorageRoot, $"{businessId:N}", $"{uploaded.Id:N}.txt"), "[fail] changed", _ct);
        (await client.PostAsync($"/api/assistants/{assistantId}/documents/{uploaded.Id}/reprocess", null, _ct)).EnsureSuccessStatusCode();
        await Task.Delay(100, _ct);
        var processed = await WaitUntilProcessedAsync(client, assistantId, uploaded.Id);

        Assert.Equal(DocumentStatus.Failed, processed.Status);
        Assert.Empty(await ChunksAsync(businessId, uploaded.Id));
        Assert.Equal(0, await VectorCountAsync(businessId, uploaded.Id));
        Assert.Empty(await SearchAsync(businessId, "Gift cards never expire."));
    }
}
