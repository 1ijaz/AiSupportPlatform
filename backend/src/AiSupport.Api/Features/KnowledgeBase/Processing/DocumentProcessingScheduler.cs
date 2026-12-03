using Hangfire;

namespace AiSupport.Api.Features.KnowledgeBase.Processing;

// Hands a document to the background processor. An interface keeps DocumentService independent of Hangfire.
public interface IDocumentProcessingScheduler
{
    void Enqueue(Guid documentId, Guid businessId);
}

public sealed class HangfireDocumentProcessingScheduler(IBackgroundJobClient jobs) : IDocumentProcessingScheduler
{
    // Hangfire stores the METHOD CALL (type, method name, serialized arguments) in its PostgreSQL tables;
    // a worker later creates the job class from DI and invokes the method. So arguments must be small and
    // serializable: ids, not entities. CancellationToken.None is replaced by the worker's shutdown token.
    public void Enqueue(Guid documentId, Guid businessId) =>
        jobs.Enqueue<DocumentProcessingJob>(job => job.ProcessAsync(documentId, businessId, CancellationToken.None));
}
