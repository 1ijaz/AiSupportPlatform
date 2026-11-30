using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace AiSupport.Api.Features.Auth;

public interface IAuthService
{
    Task<RegisterResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken);
    Task<LoginResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken);
    Task<CurrentUserResponse?> GetCurrentUserAsync(Guid userId, CancellationToken cancellationToken);
}

// Validation errors keyed by field name, so the frontend can show them next to the right input.
public sealed record RegisterResult(AuthResponse? Response, IDictionary<string, string[]> Errors)
{
    public bool Succeeded => Response is not null;
}

public enum LoginStatus { Succeeded, InvalidCredentials, LockedOut }

public sealed record LoginResult(LoginStatus Status, AuthResponse? Response = null);

public sealed class AuthService(
    AppDbContext db,
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    ITokenService tokenService,
    ILogger<AuthService> logger) : IAuthService
{
    public async Task<RegisterResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();

        Business business;
        try
        {
            business = new Business(request.BusinessName);   // trims + validates
        }
        catch (DomainValidationException ex)
        {
            // The entity calls its field "Name"; in THIS request it's "BusinessName".
            return Failed(nameof(RegisterRequest.BusinessName), ex.Message);
        }

        var user = new AppUser { BusinessId = business.Id, Email = email, UserName = email };

        // ONE transaction for both rows: we only *track* the business here, and UserManager.CreateAsync
        // calls SaveChangesAsync on the same scoped AppDbContext, which inserts the business and the user
        // together (EF orders the INSERTs by foreign key). Either both exist afterwards, or neither does.
        db.Businesses.Add(business);

        IdentityResult result;
        try
        {
            // Validates the password policy and email uniqueness BEFORE touching the database,
            // then hashes the password (the plain text is never stored).
            result = await userManager.CreateAsync(user, request.Password);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Lost a race: another request registered the same email between Identity's
            // "does it exist?" check and our INSERT. The unique index (Chunk 2.2) caught it.
            db.ChangeTracker.Clear();
            return Failed("Email", "This email is already registered.");
        }

        if (!result.Succeeded)
        {
            // Don't leave the business tracked: a later SaveChanges in this request would insert it alone.
            db.Entry(business).State = EntityState.Detached;
            return new RegisterResult(null, ToErrors(result));
        }

        logger.LogInformation("Registered business {BusinessId} with owner {UserId}", business.Id, user.Id);

        var token = tokenService.CreateAccessToken(user);
        return new RegisterResult(
            new AuthResponse(token.Token, token.ExpiresAtUtc,
                new CurrentUserResponse(user.Id, email, business.Id, business.Name)),
            new Dictionary<string, string[]>());
    }

    public async Task<LoginResult> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
        {
            // Spend the same time as a real password check. Otherwise "unknown email" answers in ~1 ms
            // and "wrong password" in ~100 ms, and an attacker can tell which emails have accounts.
            userManager.PasswordHasher.VerifyHashedPassword(TimingUser, TimingHash.Value, request.Password);
            return new LoginResult(LoginStatus.InvalidCredentials);
        }

        // Verifies the hash AND counts failures toward lockout (5 → locked for 15 minutes).
        var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);

        if (result.IsLockedOut)
        {
            logger.LogWarning("Login rejected: user {UserId} is locked out", user.Id);
            return new LoginResult(LoginStatus.LockedOut);
        }

        if (!result.Succeeded)
            return new LoginResult(LoginStatus.InvalidCredentials);

        // Tenant filter bypass, justified: login is an anonymous request, so there is no tenant yet and
        // the filter would hide every business. The user has just proven (by password) that they
        // belong to user.BusinessId, and we read only that one row.
        var businessName = await db.Businesses
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(b => b.Id == user.BusinessId)
            .Select(b => b.Name)
            .SingleAsync(cancellationToken);

        var token = tokenService.CreateAccessToken(user);
        return new LoginResult(LoginStatus.Succeeded,
            new AuthResponse(token.Token, token.ExpiresAtUtc,
                new CurrentUserResponse(user.Id, user.Email!, user.BusinessId, businessName)));
    }

    public Task<CurrentUserResponse?> GetCurrentUserAsync(Guid userId, CancellationToken cancellationToken) =>
        // Projection (Select) → SQL fetches only these 4 columns, via a JOIN to businesses.
        // AsNoTracking isn't needed: projections into DTOs are never tracked.
        db.Users
            .Where(u => u.Id == userId)
            .Select(u => new CurrentUserResponse(u.Id, u.Email!, u.BusinessId, u.Business.Name))
            .SingleOrDefaultAsync(cancellationToken);

    // A throwaway user + hash used only to equalise login timing for unknown emails.
    private static readonly AppUser TimingUser = new();
    private static readonly Lazy<string> TimingHash =
        new(() => new PasswordHasher<AppUser>().HashPassword(TimingUser, Guid.NewGuid().ToString()));

    private static RegisterResult Failed(string field, string message) =>
        new(null, new Dictionary<string, string[]> { [field] = [message] });

    // Identity error codes → the request field they belong to.
    private static Dictionary<string, string[]> ToErrors(IdentityResult result) =>
        result.Errors
            .GroupBy(e => e.Code switch
            {
                var c when c.StartsWith("Password", StringComparison.Ordinal) => "Password",
                "DuplicateEmail" or "InvalidEmail" or "DuplicateUserName" or "InvalidUserName" => "Email",
                _ => "",
            })
            // Duplicate email produces BOTH DuplicateUserName and DuplicateEmail (username = email): show one.
            .ToDictionary(g => g.Key, g => g
                .Select(e => e.Code is "DuplicateUserName" or "DuplicateEmail"
                    ? "This email is already registered."
                    : e.Description)
                .Distinct()
                .ToArray());
}
