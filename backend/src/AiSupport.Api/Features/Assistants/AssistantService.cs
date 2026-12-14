using System.Linq.Expressions;
using AiSupport.Api.AI.VectorStore;
using AiSupport.Api.Common.Storage;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.KnowledgeBase;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Assistants;

public interface IAssistantService
{
    Task<IReadOnlyList<AssistantSummaryResponse>> ListAsync(CancellationToken cancellationToken);
    Task<AssistantResponse?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<AssistantResponse> CreateAsync(AssistantRequest request, CancellationToken cancellationToken);
    Task<AssistantResponse?> UpdateAsync(Guid id, AssistantRequest request, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);
}

// CRUD for the current business's assistants. Tenant isolation is automatic:
//   • reads:  the query filter adds "WHERE business_id = @tenant", so another business's id → not found (null),
//   • writes: AppDbContext stamps/checks BusinessId on SaveChanges.
// Nothing in here mentions BusinessId, and that's the point: it can't be forgotten.
public sealed class AssistantService(
    AppDbContext db, IFileStorage storage, IVectorStore vectors, ILogger<AssistantService> logger) : IAssistantService
{
    public async Task<IReadOnlyList<AssistantSummaryResponse>> ListAsync(CancellationToken cancellationToken) =>
        await db.Assistants
            .OrderBy(a => a.Name)
            .Select(a => new AssistantSummaryResponse(a.Id, a.Name, a.Description, a.IsActive, a.UpdatedAtUtc))
            .ToListAsync(cancellationToken);

    public Task<AssistantResponse?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Assistants
            .Where(a => a.Id == id)
            .Select(ToResponse)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<AssistantResponse> CreateAsync(AssistantRequest request, CancellationToken cancellationToken)
    {
        // The entity trims and validates (DomainValidationException → 400), so values pass straight through.
        var assistant = new Assistant(
            request.Name, request.Description, request.WelcomeMessage, request.SystemInstructions, request.IsActive,
            request.CanCreateTickets, request.CanRequestRefunds, request.CanSearchWeb, request.WebSearchDomains);

        db.Assistants.Add(assistant);
        await db.SaveChangesAsync(cancellationToken);   // BusinessId stamped here

        return ToResponseCompiled(assistant);
    }

    public async Task<AssistantResponse?> UpdateAsync(Guid id, AssistantRequest request, CancellationToken cancellationToken)
    {
        var assistant = await db.Assistants.SingleOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (assistant is null)
            return null;   // doesn't exist, OR belongs to another business: the caller can't tell which

        assistant.Update(
            request.Name, request.Description, request.WelcomeMessage, request.SystemInstructions, request.IsActive,
            request.CanCreateTickets, request.CanRequestRefunds, request.CanSearchWeb, request.WebSearchDomains);
        await db.SaveChangesAsync(cancellationToken);

        return ToResponseCompiled(assistant);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        // The database cascade removes the assistant's document (and chunk) rows, but not their FILES or VECTORS,
        // which live outside PostgreSQL: note the storage keys first, and delete files and vectors once the rows are gone.
        var storageKeys = await db.Documents
            .Where(d => d.AssistantId == id)
            .Select(d => d.StorageKey)
            .ToListAsync(cancellationToken);

        // ExecuteDeleteAsync = one "DELETE ... WHERE id = @id AND business_id = @tenant" statement, no loading.
        // The tenant filter applies to it too. (It bypasses SaveChanges, so it also bypasses the write guard;
        // the filter in the WHERE clause is what protects this path.)
        var deleted = await db.Assistants.Where(a => a.Id == id).ExecuteDeleteAsync(cancellationToken);
        if (deleted == 0)
            return false;

        foreach (var key in storageKeys)
            await DocumentService.DeleteFileQuietlyAsync(storage, key, logger);
        await DocumentService.DeleteVectorsQuietlyAsync(
            () => vectors.DeleteAssistantAsync(id, CancellationToken.None), $"assistant {id}", logger);
        return true;
    }

    // One projection shared by queries (translated to SQL) and by in-memory entities (compiled).
    private static readonly Expression<Func<Assistant, AssistantResponse>> ToResponse = a => new AssistantResponse(
        a.Id, a.Name, a.Description, a.WelcomeMessage, a.SystemInstructions,
        a.IsActive, a.CanCreateTickets, a.CanRequestRefunds, a.PublicKey, a.CreatedAtUtc, a.UpdatedAtUtc,
        a.CanSearchWeb, a.WebSearchDomains);

    // Compiling an expression is expensive, so do it once.
    private static readonly Func<Assistant, AssistantResponse> ToResponseCompiled = ToResponse.Compile();
}
