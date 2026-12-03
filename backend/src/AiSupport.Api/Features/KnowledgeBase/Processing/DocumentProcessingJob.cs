using AiSupport.Api.Common.Storage;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.KnowledgeBase.Extraction;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.KnowledgeBase.Processing;

// Extracts a document's text in the BACKGROUND (Hangfire), so the upload request returns immediately.
// On a CPU, a big PDF can take many seconds, and later phases add chunking + embeddings, which take much longer.
//
// STATUS LIFECYCLE:  Uploaded ──job starts──► Processing ──► Ready
//                                                   └──────► Failed (Error says why; the user can retry)
//
// Hangfire calls ProcessAsync in its own DI scope (its own DbContext and TenantContext), possibly on another
// thread or after an app restart: the job only receives ids, never entities, and loads everything fresh.
//
// Retries are OFF: most failures are about the FILE (scanned, damaged...) and would fail again identically.
// The failure is recorded on the document instead, and the user can press "Retry" (reprocess endpoint).
[AutomaticRetry(Attempts = 0)]
public sealed class DocumentProcessingJob(
    AppDbContext db,
    TenantContext tenant,
    IFileStorage storage,
    TextExtractorResolver extractors,
    ILogger<DocumentProcessingJob> logger)
{
    // businessId was recorded when the job was enqueued by an authenticated request. Background work has no JWT,
    // so the job states its tenant explicitly; from here on the query filters and write guard work as usual.
    // cancellationToken: Hangfire substitutes the server's shutdown token.
    public async Task ProcessAsync(Guid documentId, Guid businessId, CancellationToken cancellationToken)
    {
        tenant.RunAs(businessId);

        var document = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId, cancellationToken);
        if (document is null)
        {
            logger.LogInformation("Document {DocumentId} no longer exists; nothing to process", documentId);
            return;
        }

        document.MarkProcessing();
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            ExtractedText extracted;
            await using (var file = await storage.OpenReadAsync(document.StorageKey, cancellationToken))
            {
                extracted = await extractors.For(document.Kind).ExtractAsync(file, cancellationToken);
            }

            var content = await db.DocumentContents.SingleOrDefaultAsync(c => c.DocumentId == document.Id, cancellationToken);
            if (content is null)
                db.DocumentContents.Add(new DocumentContent(document.Id, extracted.Text));
            else
                content.Replace(extracted.Text);   // reprocessing replaces the previous text

            document.MarkReady(extracted.Text.Length, extracted.PageCount);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Document {DocumentId} ready: {Characters} characters", document.Id, extracted.Text.Length);
        }
        catch (DocumentProcessingException ex)
        {
            // A problem with the file itself: tell the user, no stack trace needed.
            logger.LogInformation("Document {DocumentId} can't be processed: {Reason}", document.Id, ex.Message);
            await FailAsync(document, ex.Message);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            logger.LogError(ex, "Stored file for document {DocumentId} is missing", document.Id);
            await FailAsync(document, "The stored file is missing. Delete this document and upload it again.");
        }
        catch (DbUpdateConcurrencyException)
        {
            // The document was deleted while we were extracting (the UPDATE matched 0 rows). Nothing left to do.
            logger.LogInformation("Document {DocumentId} was deleted during processing", document.Id);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // App shutting down mid-job: put the document back in the queue state; Hangfire re-runs aborted jobs.
            db.ChangeTracker.Clear();
            await ResetAsync(documentId);
            throw;
        }
        catch (Exception ex)
        {
            // A bug or infrastructure problem: full details in the log, a generic message for the user.
            logger.LogError(ex, "Unexpected error processing document {DocumentId}", document.Id);
            await FailAsync(document, "Processing failed unexpectedly. Try again; if it keeps failing, contact support.");
        }
    }

    private async Task FailAsync(Document document, string error)
    {
        // Start from a clean change tracker: a half-added DocumentContent must not be saved along with the failure.
        db.ChangeTracker.Clear();
        var fresh = await db.Documents.SingleOrDefaultAsync(d => d.Id == document.Id, CancellationToken.None);
        if (fresh is null)
            return;
        fresh.MarkFailed(error);
        await db.SaveChangesAsync(CancellationToken.None);
    }

    private async Task ResetAsync(Guid documentId) =>
        await db.Documents.Where(d => d.Id == documentId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Uploaded), CancellationToken.None);
}
