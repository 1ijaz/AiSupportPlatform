namespace AiSupport.Api.Common.Tenancy;

// Thrown by AppDbContext when a save would write tenant-owned data for the wrong business
// (or with no business at all). This always means a BUG in our code, never bad user input,
// so it surfaces as a 500 and is logged; the write is cancelled before anything reaches the database.
public sealed class TenantViolationException(string message) : InvalidOperationException(message);
