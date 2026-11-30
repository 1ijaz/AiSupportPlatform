using System.Linq.Expressions;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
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
public sealed class AssistantService(AppDbContext db) : IAssistantService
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
        var assistant = new Assistant(
            request.Name.Trim(), Normalize(request.Description), request.WelcomeMessage.Trim(),
            request.SystemInstructions.Trim(), request.IsActive);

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
            request.Name.Trim(), Normalize(request.Description), request.WelcomeMessage.Trim(),
            request.SystemInstructions.Trim(), request.IsActive);
        await db.SaveChangesAsync(cancellationToken);

        return ToResponseCompiled(assistant);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        // ExecuteDeleteAsync = one "DELETE ... WHERE id = @id AND business_id = @tenant" statement, no loading.
        // The tenant filter applies to it too. (It bypasses SaveChanges, so it also bypasses the write guard;
        // the filter in the WHERE clause is what protects this path.)
        var deleted = await db.Assistants.Where(a => a.Id == id).ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }

    // One projection shared by queries (translated to SQL) and by in-memory entities (compiled).
    private static readonly Expression<Func<Assistant, AssistantResponse>> ToResponse = a => new AssistantResponse(
        a.Id, a.Name, a.Description, a.WelcomeMessage, a.SystemInstructions,
        a.IsActive, a.PublicKey, a.CreatedAtUtc, a.UpdatedAtUtc);

    // Compiling an expression is expensive, so do it once.
    private static readonly Func<Assistant, AssistantResponse> ToResponseCompiled = ToResponse.Compile();

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
