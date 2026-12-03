using Microsoft.AspNetCore.Mvc;

namespace AiSupport.Api.Features.KnowledgeBase;

// An assistant's knowledge base: the documents it will answer from (Phase 7).
[ApiController]
[Route("api/assistants/{assistantId:guid}/documents")]
public sealed class DocumentsController(IDocumentService documents) : ControllerBase
{
    // Body limits apply BEFORE our code runs, so a huge upload is refused while streaming in instead of being
    // buffered first. A little headroom over the file limit for the multipart framing.
    private const long MaxRequestBytes = DocumentLimits.MaxFileBytes + 64 * 1024;

    // POST /api/assistants/{id}/documents   (multipart/form-data with one part named "file")
    // MULTIPART: the browser splits the body into parts separated by a boundary string; each part has its own
    // headers (field name, original file name, content type) followed by the raw bytes.
    [HttpPost]
    [DisableFormValueModelBinding]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<DocumentResponse>> Upload(Guid assistantId, CancellationToken cancellationToken)
    {
        // We read the form OURSELVES instead of binding an IFormFile parameter (found by the live test): when the
        // size limit trips during model binding, [ApiController] answers a generic 400 with a technical message under
        // an empty field name. Reading it here lets us answer a proper 413 with a message the user understands.
        if (!Request.HasFormContentType)
        {
            ModelState.AddModelError("File", "Upload the file as multipart/form-data.");
            return ValidationProblem(ModelState);
        }

        IFormCollection form;
        try
        {
            form = await Request.ReadFormAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is InvalidDataException
                                       or BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
        {
            return FileTooLarge();
        }

        var file = form.Files.GetFile("file");
        if (file is null)
        {
            ModelState.AddModelError("File", "Choose a file to upload.");
            return ValidationProblem(ModelState);
        }

        // A file just over the limit fits in the request headroom and gets here: same answer as a huge one
        // (found by testing: it used to be 400 here but 413 above for the same mistake).
        if (file.Length > DocumentLimits.MaxFileBytes)
            return FileTooLarge();

        // IFormFile has already buffered the upload (memory for small files, a temp file for larger ones),
        // so this stream is seekable: the validator can read the start and rewind.
        await using var content = file.OpenReadStream();
        var document = await documents.UploadAsync(assistantId, file.FileName, content, cancellationToken);
        return document is null
            ? NotFound()
            : Created($"/api/assistants/{assistantId}/documents/{document.Id}", document);
    }

    private ObjectResult FileTooLarge() => Problem(
        statusCode: StatusCodes.Status413PayloadTooLarge,
        title: "File too large",
        detail: $"The file is larger than {DocumentLimits.MaxFileBytes / (1024 * 1024)} MB.");

    // GET /api/assistants/{id}/documents   (newest first)
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<DocumentResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<DocumentResponse>>> List(Guid assistantId, CancellationToken cancellationToken)
    {
        var list = await documents.ListAsync(assistantId, cancellationToken);
        return list is null ? NotFound() : Ok(list);
    }

    // POST /api/assistants/{id}/documents/{documentId}/reprocess → 202 Accepted: queued, not done yet.
    [HttpPost("{documentId:guid}/reprocess")]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentResponse>> Reprocess(Guid assistantId, Guid documentId, CancellationToken cancellationToken)
    {
        var document = await documents.ReprocessAsync(assistantId, documentId, cancellationToken);
        return document is null ? NotFound() : Accepted(document);
    }

    // DELETE /api/assistants/{id}/documents/{documentId}
    [HttpDelete("{documentId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid assistantId, Guid documentId, CancellationToken cancellationToken) =>
        await documents.DeleteAsync(assistantId, documentId, cancellationToken) ? NoContent() : NotFound();
}
