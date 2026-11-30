using System.Buffers.Text;
using System.Security.Cryptography;
using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// An AI customer-support assistant configured by a business, e.g. "Acme Returns Helper".
// From Phase 4 on, its fields become the AI's instructions; from Phase 7, customers chat with it
// through a public page identified by PublicKey.
public sealed class Assistant : ITenantOwned
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int WelcomeMessageMaxLength = 500;
    // ~1,000 tokens. Small local models have limited context windows (Phase 4), and everything here
    // is sent with EVERY chat request, so instructions must stay concise.
    public const int SystemInstructionsMaxLength = 4000;
    public const int PublicKeyLength = 22; // 16 random bytes in Base64Url

    public Guid Id { get; private set; } = Guid.CreateVersion7();

    // Set by AppDbContext when the assistant is first saved (from the caller's token), never by callers.
    public Guid BusinessId { get; private set; }

    public string Name { get; private set; }

    // Internal note for the business ("handles returns for EU customers"). Never shown to customers.
    public string? Description { get; private set; }

    // The first message a customer sees when the chat opens.
    public string WelcomeMessage { get; private set; }

    // The SYSTEM PROMPT: tone, scope and rules for the AI ("Only answer questions about Acme orders...").
    // Confidential: returned by the admin API only, never to customers (prompt-leak protection).
    public string SystemInstructions { get; private set; }

    // Inactive assistants keep their configuration but don't serve customers (Phase 7).
    // New assistants start as drafts: going live is a deliberate step.
    public bool IsActive { get; private set; }

    // Unguessable id customers use to reach this assistant without logging in (Phase 7 chat link/widget).
    // Not a secret like a password (it will appear in web pages), but random so it can't be enumerated.
    public string PublicKey { get; private set; } = NewPublicKey();

    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    public Assistant(string name, string? description, string welcomeMessage, string systemInstructions, bool isActive = false)
    {
        Name = name;
        Description = description;
        WelcomeMessage = welcomeMessage;
        SystemInstructions = systemInstructions;
        IsActive = isActive;
    }

    // Used by EF Core when loading rows (it sets properties itself). The parameter names of the public
    // constructor don't cover every property, so EF needs this one.
    private Assistant()
    {
        Name = WelcomeMessage = SystemInstructions = "";
    }

    public void Update(string name, string? description, string welcomeMessage, string systemInstructions, bool isActive)
    {
        Name = name;
        Description = description;
        WelcomeMessage = welcomeMessage;
        SystemInstructions = systemInstructions;
        IsActive = isActive;
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    // 128 bits from a cryptographic RNG: guessing a valid key is practically impossible.
    // Base64Url uses only URL-safe characters (A-Z a-z 0-9 - _), so it fits in links unescaped.
    private static string NewPublicKey() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
}
