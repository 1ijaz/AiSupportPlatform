using AiSupport.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Businesses;

public interface IBusinessService
{
    Task<BusinessResponse?> GetCurrentAsync(CancellationToken cancellationToken);
    Task<BusinessResponse?> UpdateCurrentAsync(UpdateBusinessRequest request, CancellationToken cancellationToken);
}

// "Current business" = the one in the caller's token. Notice there is NO "WHERE id = @businessId"
// anywhere in this class: the tenant query filter adds it to every query automatically.
// With the filter, db.Businesses contains exactly one row (yours), or none if the tenant is missing.
public sealed class BusinessService(AppDbContext db) : IBusinessService
{
    public Task<BusinessResponse?> GetCurrentAsync(CancellationToken cancellationToken) =>
        db.Businesses
            .Select(b => new BusinessResponse(b.Id, b.Name, b.CreatedAtUtc))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<BusinessResponse?> UpdateCurrentAsync(UpdateBusinessRequest request, CancellationToken cancellationToken)
    {
        // Load the TRACKED entity (no projection), change it, save: EF compares the snapshot it took
        // at load time and issues "UPDATE businesses SET name = @p WHERE id = @id" for the changed column only.
        var business = await db.Businesses.SingleOrDefaultAsync(cancellationToken);
        if (business is null)
            return null;

        business.Rename(request.Name);   // trims + validates (DomainValidationException → 400)
        await db.SaveChangesAsync(cancellationToken);

        return new BusinessResponse(business.Id, business.Name, business.CreatedAtUtc);
    }
}
