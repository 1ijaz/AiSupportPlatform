using System.Buffers.Text;
using System.Security.Cryptography;
using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// An AI customer-support assistant configured by a business, e.g. "Acme Returns Helper".
// From Phase 4 on, its fields become the AI's instructions; from Phase 7, customers chat with it
// through a public page identified by PublicKey.
public sealed class Assistant : ITenantOwned
{
    public const int NameMinLength = 2;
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

    // May the AI create support tickets (Phase 9)? Off by default: a tool that WRITES data is something the business
    // switches on deliberately (least privilege). Read-only tools are offered whenever there is data to read.
    public bool CanCreateTickets { get; private set; }

    // May the AI REQUEST refunds (10.3)? Off by default, like tickets. Even when on, the AI only asks: every refund waits
    // for a person in the business to approve it (human in the loop) before anything changes.
    public bool CanRequestRefunds { get; private set; }

    // Unguessable id customers use to reach this assistant without logging in (Phase 7 chat link/widget).
    // Not a secret like a password (it will appear in web pages), but random so it can't be enumerated.
    public string PublicKey { get; private set; } = NewPublicKey();

    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    // INVARIANTS (Chunk 3.4): every value is trimmed and validated here, so an Assistant can't hold
    // invalid data no matter which code creates or changes it. Field names match the request DTO.
    public Assistant(string name, string? description, string welcomeMessage, string systemInstructions, bool isActive = false,
        bool canCreateTickets = false, bool canRequestRefunds = false)
    {
        Name = WelcomeMessage = SystemInstructions = "";
        Apply(name, description, welcomeMessage, systemInstructions, isActive, canCreateTickets, canRequestRefunds);
    }

    // For EF Core when loading rows: data already in the database is not re-validated on read.
    private Assistant()
    {
        Name = WelcomeMessage = SystemInstructions = "";
    }

    public void Update(string name, string? description, string welcomeMessage, string systemInstructions, bool isActive,
        bool canCreateTickets = false, bool canRequestRefunds = false)
    {
        Apply(name, description, welcomeMessage, systemInstructions, isActive, canCreateTickets, canRequestRefunds);
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    // Validate EVERYTHING first, then assign: a failed update must not leave the entity half-changed.
    private void Apply(string name, string? description, string welcomeMessage, string systemInstructions, bool isActive,
        bool canCreateTickets, bool canRequestRefunds)
    {
        var validName = DomainText.Required(name, "Name", "Name", NameMaxLength, NameMinLength);
        var validDescription = DomainText.Optional(description, "Description", "Description", DescriptionMaxLength);
        var validWelcome = DomainText.Required(welcomeMessage, "WelcomeMessage", "Welcome message", WelcomeMessageMaxLength);
        var validInstructions = DomainText.Required(
            systemInstructions, "SystemInstructions", "System prompt", SystemInstructionsMaxLength);

        Name = validName;
        Description = validDescription;
        WelcomeMessage = validWelcome;
        SystemInstructions = validInstructions;
        IsActive = isActive;
        CanCreateTickets = canCreateTickets;
        CanRequestRefunds = canRequestRefunds;
    }

    // 128 bits from a cryptographic RNG: guessing a valid key is practically impossible.
    // Base64Url uses only URL-safe characters (A-Z a-z 0-9 - _), so it fits in links unescaped.
    private static string NewPublicKey() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
}
