using System.Diagnostics;
using AiSupport.Api.AI;
using AiSupport.Api.AI.Embeddings;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Common.Storage;
using AiSupport.Api.Common.Tenancy;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.KnowledgeBase.Chunking;
using AiSupport.Api.Features.KnowledgeBase.Extraction;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.KnowledgeBase.Processing;

// The INGESTION PIPELINE, run in the BACKGROUND (Hangfire) so the upload request returns immediately:
//
//   file ──extract──► text ──chunk──► pieces ──embed──► vectors ──► Qdrant (vectors) + PostgreSQL (text, chunks)
//
// On a CPU, embedding a long document takes from seconds to minutes; that's why this isn't done during the upload.
//
// STATUS LIFECYCLE:  Uploaded ──job starts──► Processing ──► Ready   (searchable)
//                                                   └──────► Failed  (Error says why; the user can retry)
//
// TWO STORES, NO SHARED TRANSACTION. PostgreSQL and Qdrant can't commit together, so the order is chosen to make every
// failure harmless:
//   1. Do all the slow work (extract, chunk, embed) WITHOUT writing anything.
//   2. Qdrant: upsert the new vectors, then remove the document's old ones (never a moment with no vectors).
//   3. PostgreSQL, one transaction: text + chunk rows + Ready.
//   If step 3 fails, or anything fails, the document's vectors are removed again: a document that isn't Ready must
//   never be found by search. Vectors whose chunk row doesn't exist are also ignored at search time (defence in depth).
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
    TextChunker chunker,
    ITextEmbedder embedder,
    IVectorStore vectors,
    ILogger<DocumentProcessingJob> logger)
{
    // businessId was recorded when the job was enqueued by an authenticated request. Background work has no JWT,
    // so the job states its tenant explicitly; from here on the query filters, write guard and vector store
    // tenancy work as usual. cancellationToken: Hangfire substitutes the server's shutdown token.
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
            var stopwatch = Stopwatch.StartNew();

            // 1. Slow work, no writes.
            ExtractedText extracted;
            await using (var file = await storage.OpenReadAsync(document.StorageKey, cancellationToken))
            {
                extracted = await extractors.For(document.Kind).ExtractAsync(file, cancellationToken);
            }
            var extractMs = stopwatch.ElapsedMilliseconds;

            var pieces = chunker.Split(extracted.Text);
            var chunks = pieces.Select(p => new DocumentChunk(document.Id, p.Index, p.StartOffset, p.Text)).ToList();
            var embeddings = await embedder.EmbedDocumentsAsync(chunks.Select(c => c.Text).ToList(), cancellationToken);
            var embedMs = stopwatch.ElapsedMilliseconds - extractMs;

            // 2. Vectors first. The chunk row ids double as the point ids.
            await vectors.ReplaceDocumentAsync(document.Id,
                chunks.Select((c, i) => new ChunkVector(c.Id, document.AssistantId, document.Id, c.Index, embeddings[i])).ToList(),
                cancellationToken);

            // 3. Text, chunks and status together. Reprocessing REPLACES everything; nothing is duplicated.
            var content = await db.DocumentContents.SingleOrDefaultAsync(c => c.DocumentId == document.Id, cancellationToken);
            if (content is null)
                db.DocumentContents.Add(new DocumentContent(document.Id, extracted.Text));
            else
                content.Replace(extracted.Text);
            db.DocumentChunks.AddRange(chunks);
            document.MarkReady(extracted.Text.Length, extracted.PageCount, chunks.Count);
            await SaveInTransactionAsync(
                () => db.DocumentChunks.Where(c => c.DocumentId == document.Id).ExecuteDeleteAsync(cancellationToken),
                cancellationToken);

            logger.LogInformation(
                "Document {DocumentId} ready: {Characters} characters, {Chunks} chunks (extract {ExtractMs} ms, embed {EmbedMs} ms, total {TotalMs} ms)",
                document.Id, extracted.Text.Length, chunks.Count, extractMs, embedMs, stopwatch.ElapsedMilliseconds);
        }
        catch (DocumentProcessingException ex)
        {
            // A problem with the file itself: tell the user, no stack trace needed.
            logger.LogInformation("Document {DocumentId} can't be processed: {Reason}", document.Id, ex.Message);
            await FailAsync(document.Id, ex.Message);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            logger.LogError(ex, "Stored file for document {DocumentId} is missing", document.Id);
            await FailAsync(document.Id, "The stored file is missing. Delete this document and upload it again.");
        }
        catch (AiUnavailableException ex)
        {
            // Ollama or Qdrant is down: temporary, and not the file's fault. Say so, so the user knows Retry will help.
            logger.LogWarning(ex, "AI services unavailable while processing document {DocumentId}", document.Id);
            await FailAsync(document.Id, $"{ex.Message} Press Retry once it's running again.");
        }
        catch (DbUpdateConcurrencyException)
        {
            // The document was deleted while we were working (the UPDATE matched 0 rows). Its rows are gone (cascade),
            // but the vectors we just wrote aren't covered by the database: remove them.
            logger.LogInformation("Document {DocumentId} was deleted during processing", document.Id);
            await RemoveVectorsQuietlyAsync(document.Id);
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
            await FailAsync(document.Id, "Processing failed unexpectedly. Try again; if it keeps failing, contact support.");
        }
    }

    // Runs a bulk statement (deleting the old chunks) and SaveChanges (the new ones) in ONE transaction.
    // The DbContext retries transient failures (EnableRetryOnFailure); a retrying strategy can only replay a
    // transaction it controls, so the whole unit goes through CreateExecutionStrategy().ExecuteAsync.
    // acceptAllChangesOnSuccess: false keeps the pending inserts pending until the commit really succeeded, so a
    // replayed attempt inserts them again instead of assuming they were saved.
    private Task SaveInTransactionAsync(Func<Task> beforeSave, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await beforeSave();
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.AcceptAllChanges();
        });

    private async Task FailAsync(Guid documentId, string error)
    {
        // A failed document must not stay searchable (e.g. vectors written before the database step failed, or
        // left over from an earlier successful run).
        await RemoveVectorsQuietlyAsync(documentId);

        // Start from a clean change tracker: half-added chunks/text must not be saved along with the failure.
        db.ChangeTracker.Clear();
        var fresh = await db.Documents.SingleOrDefaultAsync(d => d.Id == documentId, CancellationToken.None);
        if (fresh is null)
            return;
        fresh.MarkFailed(error);
        // Chunk rows from an earlier successful run go too: a Failed document has no chunks anywhere.
        await SaveInTransactionAsync(
            () => db.DocumentChunks.Where(c => c.DocumentId == documentId).ExecuteDeleteAsync(CancellationToken.None),
            CancellationToken.None);
    }

    private async Task RemoveVectorsQuietlyAsync(Guid documentId)
    {
        try
        {
            await vectors.DeleteDocumentAsync(documentId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            // Qdrant down too: the leftover vectors have no Ready document / chunk rows, so search ignores them.
            logger.LogWarning(ex, "Could not remove vectors of document {DocumentId}", documentId);
        }
    }

    private async Task ResetAsync(Guid documentId) =>
        await db.Documents.Where(d => d.Id == documentId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Uploaded), CancellationToken.None);
}
