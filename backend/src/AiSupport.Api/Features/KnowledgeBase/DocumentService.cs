using System.Linq.Expressions;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Common.Storage;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.KnowledgeBase.Processing;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.KnowledgeBase;

public interface IDocumentService
{
    // null = assistant not found (or another business's) → 404.
    Task<DocumentResponse?> UploadAsync(Guid assistantId, string fileName, Stream content, CancellationToken cancellationToken);
    Task<IReadOnlyList<DocumentResponse>?> ListAsync(Guid assistantId, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid assistantId, Guid documentId, CancellationToken cancellationToken);

    // Queue the document for (re)processing, e.g. after a failure. null = not found.
    Task<DocumentResponse?> ReprocessAsync(Guid assistantId, Guid documentId, CancellationToken cancellationToken);
}

public sealed class DocumentService(
    AppDbContext db,
    IFileStorage storage,
    ITenantContext tenant,
    IDocumentProcessingScheduler scheduler,
    IVectorStore vectors,
    ILogger<DocumentService> logger) : IDocumentService
{
    public async Task<DocumentResponse?> UploadAsync(
        Guid assistantId, string fileName, Stream content, CancellationToken cancellationToken)
    {
        // Tenant-filtered: another business's assistant id is simply "not found".
        if (!await db.Assistants.AnyAsync(a => a.Id == assistantId, cancellationToken))
            return null;

        var kind = UploadValidator.Validate(fileName, content);
        var document = new Document(assistantId, CleanFileName(fileName), kind, content.Length);
        document.AssignStorageKey(tenant.BusinessId
            ?? throw new TenantViolationException("Cannot store a document without a current tenant."));

        // FILE FIRST, then the row. If the INSERT fails, delete the file again ("compensation"), so we never
        // keep a row that points at a missing file. (A crash between the two steps can leave an orphaned FILE,
        // which is harmless and could be swept by a cleanup job; the reverse would break the app.)
        await storage.SaveAsync(document.StorageKey, content, cancellationToken);
        try
        {
            db.Documents.Add(document);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await storage.DeleteAsync(document.StorageKey, CancellationToken.None);
            throw;
        }

        logger.LogInformation("Stored document {DocumentId} ({Kind}, {SizeBytes} bytes) for assistant {AssistantId}",
            document.Id, kind, document.SizeBytes, assistantId);

        // Text extraction happens in the background (Hangfire); the response says "Uploaded" and the UI polls.
        TryEnqueue(document);
        return ToResponseCompiled(document);
    }

    public async Task<DocumentResponse?> ReprocessAsync(Guid assistantId, Guid documentId, CancellationToken cancellationToken)
    {
        var document = await db.Documents
            .SingleOrDefaultAsync(d => d.Id == documentId && d.AssistantId == assistantId, cancellationToken);
        if (document is null)
            return null;

        document.MarkQueued();
        await db.SaveChangesAsync(cancellationToken);
        TryEnqueue(document);
        return ToResponseCompiled(document);
    }

    // The row is already committed. If queueing fails (Hangfire's storage unreachable), the document simply
    // stays "Uploaded" and can be retried; the upload itself shouldn't fail because of it.
    private void TryEnqueue(Document document)
    {
        try
        {
            scheduler.Enqueue(document.Id, document.BusinessId);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not queue document {DocumentId} for processing", document.Id);
        }
    }

    public async Task<IReadOnlyList<DocumentResponse>?> ListAsync(Guid assistantId, CancellationToken cancellationToken)
    {
        if (!await db.Assistants.AnyAsync(a => a.Id == assistantId, cancellationToken))
            return null;

        return await db.Documents
            .Where(d => d.AssistantId == assistantId)
            .OrderByDescending(d => d.CreatedAtUtc)
            .Select(ToResponse)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid assistantId, Guid documentId, CancellationToken cancellationToken)
    {
        var document = await db.Documents
            .SingleOrDefaultAsync(d => d.Id == documentId && d.AssistantId == assistantId, cancellationToken);
        if (document is null)
            return false;

        // Row first (cascade removes its text and chunk rows), then the file and the vectors. A failure after the
        // row is gone only leaves an orphaned file or orphaned vectors behind: harmless, because search ignores
        // vectors whose chunk row no longer exists. The reverse order could leave a row pointing at nothing.
        db.Documents.Remove(document);
        await db.SaveChangesAsync(cancellationToken);
        await DeleteFileQuietlyAsync(storage, document.StorageKey, logger);
        await DeleteVectorsQuietlyAsync(
            () => vectors.DeleteDocumentAsync(document.Id, CancellationToken.None), $"document {document.Id}", logger);
        return true;
    }

    internal static async Task DeleteVectorsQuietlyAsync(Func<Task> delete, string owner, ILogger logger)
    {
        try
        {
            await delete();
        }
        catch (Exception ex)
        {
            // Qdrant down: the user's delete still succeeded; the leftover vectors are unreachable (no chunk rows).
            logger.LogWarning(ex, "Could not delete the vectors of {Owner}; they are now orphaned", owner);
        }
    }

    internal static async Task DeleteFileQuietlyAsync(IFileStorage storage, string key, ILogger logger)
    {
        try
        {
            await storage.DeleteAsync(key, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Could not delete stored file {StorageKey}; it is now orphaned", key);
        }
    }

    // Keep only the name part (browsers may send "C:\fakepath\x.pdf"), drop control characters, cap the length.
    // It's only ever DISPLAYED; storage uses our generated key.
    private static string CleanFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return name.Length <= Document.FileNameMaxLength ? name : name[^Document.FileNameMaxLength..];
    }

    private static readonly Expression<Func<Document, DocumentResponse>> ToResponse = d => new DocumentResponse(
        d.Id, d.AssistantId, d.FileName, d.Kind, d.SizeBytes, d.Status, d.Error,
        d.CharacterCount, d.PageCount, d.ChunkCount, d.CreatedAtUtc, d.ProcessedAtUtc);

    private static readonly Func<Document, DocumentResponse> ToResponseCompiled = ToResponse.Compile();
}
