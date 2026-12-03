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
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType<DocumentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<DocumentResponse>> Upload(Guid assistantId, IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            ModelState.AddModelError("File", "Choose a file to upload.");
            return ValidationProblem(ModelState);
        }

        // IFormFile has already buffered the upload (memory for small files, a temp file for larger ones),
        // so this stream is seekable: the validator can read the start and rewind.
        await using var content = file.OpenReadStream();
        var document = await documents.UploadAsync(assistantId, file.FileName, content, cancellationToken);
        return document is null
            ? NotFound()
            : Created($"/api/assistants/{assistantId}/documents/{document.Id}", document);
    }

    // GET /api/assistants/{id}/documents   (newest first)
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<DocumentResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<DocumentResponse>>> List(Guid assistantId, CancellationToken cancellationToken)
    {
        var list = await documents.ListAsync(assistantId, cancellationToken);
        return list is null ? NotFound() : Ok(list);
    }

    // DELETE /api/assistants/{id}/documents/{documentId}
    [HttpDelete("{documentId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid assistantId, Guid documentId, CancellationToken cancellationToken) =>
        await documents.DeleteAsync(assistantId, documentId, cancellationToken) ? NoContent() : NotFound();
}
