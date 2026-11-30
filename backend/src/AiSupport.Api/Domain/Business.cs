namespace AiSupport.Api.Domain;

// A Business is a TENANT: one company using the platform (e.g. "Acme Shoes").
// Almost everything else (users, assistants, documents, conversations) will belong to
// exactly one Business through a BusinessId column. That's the multi-tenancy model (Chunk 2.4).
//
// This is a plain C# class (an "entity"). It knows nothing about the database; how it maps
// to a table lives in Data/Configurations/BusinessConfiguration.cs.
public sealed class Business
{
    // Guid v7 = time-ordered GUID (.NET 9+). Unlike random v4 GUIDs, new values sort after
    // older ones, so inserts append to the end of the primary-key index instead of
    // scattering across it. IDs are also unguessable and safe to expose in URLs, unlike 1, 2, 3...
    public Guid Id { get; private set; } = Guid.CreateVersion7();

    public string Name { get; private set; }

    // Always store UTC. Npgsql maps DateTimeOffset to PostgreSQL "timestamp with time zone"
    // and requires offset 0, so a local time can't slip in by accident.
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    public Business(string name)
    {
        Name = name;
    }

    // Behaviour lives on the entity: callers can't set Name to anything without going
    // through this method (private setters). Validation rules join it in Chunk 3.1.
    public void Rename(string name) => Name = name;
}
