using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.Assistants;
using AiSupport.Api.Features.KnowledgeBase;
using AiSupport.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace AiSupport.IntegrationTests.KnowledgeBase;

public sealed class DocumentEndpointsTests(ApiFactory api)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private async Task<(HttpClient Client, Guid AssistantId)> SetupAsync(string business = "Docs Co")
    {
        var owner = await api.RegisterAsync(business);
        var client = api.CreateClient(owner.AccessToken);
        var created = await client.PostAsJsonAsync("/api/assistants",
            new AssistantRequest("Helper", null, "Hi", "Be brief.", false), _ct);
        created.EnsureSuccessStatusCode();
        return (client, (await created.Content.ReadFromJsonAsync<AssistantResponse>(_ct))!.Id);
    }

    private Task<HttpResponseMessage> UploadAsync(HttpClient client, Guid assistantId, string fileName, byte[] bytes,
        string contentType = "application/octet-stream")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        form.Add(file, "file", fileName);
        return client.PostAsync($"/api/assistants/{assistantId}/documents", form, _ct);
    }

    private async Task<DocumentResponse> UploadOkAsync(HttpClient client, Guid assistantId, string fileName, byte[] bytes)
    {
        var response = await UploadAsync(client, assistantId, fileName, bytes);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DocumentResponse>(Json, _ct))!;
    }

    private async Task<string> ExpectFileError(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(_ct);
        return Assert.Single(problem!.Errors["File"]);
    }

    private string[] StoredFilesFor(Guid documentId) =>
        Directory.Exists(api.StorageRoot)
            ? Directory.GetFiles(api.StorageRoot, $"{documentId:N}.*", SearchOption.AllDirectories)
            : [];

    // ── Upload ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("faq.txt", DocumentKind.Txt)]
    [InlineData("POLICY.PDF", DocumentKind.Pdf)]   // extension check is case-insensitive
    [InlineData("guide.docx", DocumentKind.Docx)]
    public async Task Valid_files_are_stored_and_wait_for_processing(string fileName, DocumentKind kind)
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;
        var bytes = kind switch
        {
            DocumentKind.Txt => TestFiles.Txt(),
            DocumentKind.Pdf => TestFiles.PdfHeaderOnly(),
            _ => TestFiles.Docx(),
        };

        var document = await UploadOkAsync(client, assistantId, fileName, bytes);

        Assert.Equal(fileName, document.FileName);
        Assert.Equal(kind, document.Kind);
        Assert.Equal(bytes.Length, document.SizeBytes);
        Assert.Equal(DocumentStatus.Uploaded, document.Status);
        var stored = Assert.Single(StoredFilesFor(document.Id));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(stored, _ct));   // byte-for-byte what was uploaded
    }

    [Fact]
    public async Task Client_file_name_never_decides_where_the_file_is_written()
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;

        var document = await UploadOkAsync(client, assistantId, @"..\..\..\appsettings.txt", TestFiles.Txt());

        Assert.Equal("appsettings.txt", document.FileName);   // path parts stripped for display
        var stored = Assert.Single(StoredFilesFor(document.Id));
        Assert.StartsWith(Path.GetFullPath(api.StorageRoot), Path.GetFullPath(stored));
        Assert.EndsWith($"{document.Id:N}.txt", stored);       // our generated name, not theirs
    }

    [Fact]
    public async Task Renamed_executable_is_rejected_by_its_magic_bytes()
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;
        byte[] exe = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00];   // "MZ": a Windows executable

        var message = await ExpectFileError(await UploadAsync(client, assistantId, "policy.pdf", exe, "application/pdf"));

        Assert.Equal("This file has a .pdf name but isn't a PDF.", message);
    }

    [Theory]
    [InlineData("photo.png", "Only .txt, .pdf, .docx files are supported.")]
    [InlineData("noextension", "Only .txt, .pdf, .docx files are supported.")]
    public async Task Unsupported_types_are_rejected(string fileName, string expected)
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;

        Assert.Equal(expected, await ExpectFileError(await UploadAsync(client, assistantId, fileName, [1, 2, 3])));
    }

    [Fact]
    public async Task Zip_that_is_not_a_word_document_is_rejected()
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;

        var message = await ExpectFileError(await UploadAsync(client, assistantId, "fake.docx",
            TestFiles.Docx(includeDocumentPart: false)));

        Assert.Equal("This file has a .docx name but isn't a Word document.", message);
    }

    [Fact]
    public async Task Binary_or_non_utf8_text_files_are_rejected()
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;

        var binary = await ExpectFileError(await UploadAsync(client, assistantId, "a.txt", [0x41, 0x00, 0x42]));
        var latin1 = await ExpectFileError(await UploadAsync(client, assistantId, "b.txt", [0x43, 0x61, 0x66, 0xE9]));   // "Café" in Latin-1

        Assert.Equal("This file has a .txt name but contains binary data.", binary);
        Assert.Equal("Text files must be saved as UTF-8.", latin1);
    }

    [Fact]
    public async Task Empty_and_missing_files_are_rejected()
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;

        var empty = await UploadAsync(client, assistantId, "empty.txt", []);
        var missing = await client.PostAsync($"/api/assistants/{assistantId}/documents",
            new MultipartFormDataContent { { new StringContent("x"), "notAFile" } }, _ct);

        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }

    [Fact]
    public async Task Files_over_10_MB_are_rejected_and_not_stored()
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;
        var tooBig = new byte[DocumentLimits.MaxFileBytes + 1];
        "%PDF-"u8.CopyTo(tooBig);

        var response = await UploadAsync(client, assistantId, "huge.pdf", tooBig);

        // The form limit trips while reading the body; the action turns that into a readable 413
        // (not MVC's generic 400 with a technical message: found by the 5.3 live test).
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(_ct);
        Assert.Equal("The file is larger than 10 MB.", problem!.Detail);
        var list = await client.GetFromJsonAsync<List<DocumentResponse>>($"/api/assistants/{assistantId}/documents", Json, _ct);
        Assert.Empty(list!);
    }

    // ── List & delete ───────────────────────────────────────────────────────

    [Fact]
    public async Task List_shows_newest_first_and_delete_removes_row_and_file()
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;
        var first = await UploadOkAsync(client, assistantId, "first.txt", TestFiles.Txt("one"));
        var second = await UploadOkAsync(client, assistantId, "second.txt", TestFiles.Txt("two"));

        var list = await client.GetFromJsonAsync<List<DocumentResponse>>($"/api/assistants/{assistantId}/documents", Json, _ct);
        Assert.Equal([second.Id, first.Id], list!.Select(d => d.Id));

        var delete = await client.DeleteAsync($"/api/assistants/{assistantId}/documents/{first.Id}", _ct);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Empty(StoredFilesFor(first.Id));
        var after = await client.GetFromJsonAsync<List<DocumentResponse>>($"/api/assistants/{assistantId}/documents", Json, _ct);
        Assert.Equal([second.Id], after!.Select(d => d.Id));
    }

    [Fact]
    public async Task Deleting_the_assistant_deletes_its_document_files_too()
    {
        var (client, assistantId) = await SetupAsync();
        using var _ = client;
        var document = await UploadOkAsync(client, assistantId, "policy.txt", TestFiles.Txt());
        Assert.Single(StoredFilesFor(document.Id));

        (await client.DeleteAsync($"/api/assistants/{assistantId}", _ct)).EnsureSuccessStatusCode();

        Assert.Empty(StoredFilesFor(document.Id));
    }

    // ── Tenant isolation ────────────────────────────────────────────────────

    [Fact]
    public async Task Another_business_cannot_upload_list_or_delete()
    {
        var (clientA, assistantA) = await SetupAsync("Owner A");
        using var _ = clientA;
        var documentA = await UploadOkAsync(clientA, assistantA, "secret.txt", TestFiles.Txt("internal"));
        var b = await api.RegisterAsync("Intruder B");
        using var clientB = api.CreateClient(b.AccessToken);

        Assert.Equal(HttpStatusCode.NotFound, (await UploadAsync(clientB, assistantA, "x.txt", TestFiles.Txt())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await clientB.GetAsync($"/api/assistants/{assistantA}/documents", _ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await clientB.DeleteAsync($"/api/assistants/{assistantA}/documents/{documentA.Id}", _ct)).StatusCode);

        Assert.Single(StoredFilesFor(documentA.Id));   // untouched
    }
}
