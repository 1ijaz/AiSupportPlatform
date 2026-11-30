namespace AiSupport.Api.Common.Tenancy;

// Marker for entities that belong to ONE business (assistants, documents, conversations...).
// AppDbContext automatically gives every implementing entity the tenant query filter,
// so no query can forget "WHERE business_id = @current".
//
// AppUser is deliberately NOT tenant-owned: login must find a user by email BEFORE we know
// their tenant. Queries listing a business's users must filter by BusinessId explicitly.
public interface ITenantOwned
{
    Guid BusinessId { get; }
}
