namespace AiSupport.Api.Domain;

// A Business is a TENANT: one company using the platform (e.g. "Acme Shoes").
// Almost everything else (users, assistants, documents, conversations) will belong to
// exactly one Business through a BusinessId column. That's the multi-tenancy model (Chunk 2.4).
//
// This is a plain C# class (an "entity"). It knows nothing about the database; how it maps
// to a table lives in Data/Configurations/BusinessConfiguration.cs.
//
// INVARIANTS (Chunk 3.4): a Business can't exist with an invalid name, whoever creates it
// (an API request, a seed script, a future background job). The API's DTO validation gives
// friendly early errors; these checks are the guarantee.
public sealed class Business
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 200;

    // Guid v7 = time-ordered GUID (.NET 9+): a millisecond timestamp followed by random bits. Unlike random v4
    // GUIDs, ids from later milliseconds sort after earlier ones, so inserts land near the end of the primary-key
    // index instead of scattering across it. (Within the same millisecond the order is random.)
    // IDs are also unguessable and safe to expose in URLs, unlike 1, 2, 3...
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    public string Name { get; private set; }

    // Always store UTC. Npgsql maps DateTimeOffset to PostgreSQL "timestamp with time zone"
    // and requires offset 0, so a local time can't slip in by accident.
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    public Business(string name)
    {
        Name = ValidName(name);
    }

    // For EF Core when loading rows: data already in the database is not re-validated on read.
    private Business()
    {
        Name = "";
    }

    // Behaviour lives on the entity: callers can't set Name without going through validation (private setters).
    public void Rename(string name) => Name = ValidName(name);

    private static string ValidName(string name) =>
        DomainText.Required(name, "Name", "Business name", NameMaxLength, NameMinLength);
}
