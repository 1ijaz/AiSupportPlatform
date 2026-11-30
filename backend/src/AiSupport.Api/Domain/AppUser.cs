using Microsoft.AspNetCore.Identity;

namespace AiSupport.Api.Domain;

// A person who logs in to manage a business's assistants (the admin app).
// Customers chatting with an assistant are NOT AppUsers; they stay anonymous (see ARCHITECTURE.md).
//
// IdentityUser<Guid> already provides Email, UserName, PasswordHash, SecurityStamp, lockout fields, etc.
// We only add what is specific to us: which Business (tenant) the user belongs to.
public sealed class AppUser : IdentityUser<Guid>
{
    public AppUser()
    {
        // Same Guid v7 strategy as Business: time-ordered, unguessable.
        Id = Guid.CreateVersion7();
        SecurityStamp = Guid.NewGuid().ToString();
    }

    // Every user belongs to exactly ONE business. This value ends up in the JWT (Chunk 2.3)
    // and drives tenant isolation (Chunk 2.4), so it is set once at registration and never changed.
    public Guid BusinessId { get; init; }

    public Business Business { get; init; } = null!;

    public DateTimeOffset CreatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
}
