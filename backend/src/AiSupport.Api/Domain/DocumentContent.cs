using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// The plain text extracted from a Document (5.2/5.3), in its own table (1:1, same primary key).
// Why not a column on Document? The text can be hundreds of kilobytes, and documents are listed often:
// keeping it separate means listing never drags the text along. Phase 6 reads it to build chunks.
//
// Tenant-owned in its own right (not just "via its Document"): Phase 6 will query this table directly, and
// the tenant filter only protects tables whose entity implements ITenantOwned.
public sealed class DocumentContent : ITenantOwned
{
    // Safety cap: ~2 million characters (about 1,000 dense pages). Protects memory and later embedding time.
    public const int MaxCharacters = 2_000_000;

    public Guid DocumentId { get; private set; }
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext
    public string Text { get; private set; }

    public DocumentContent(Guid documentId, string text)
    {
        DocumentId = documentId;
        Text = text;
    }

    public void Replace(string text) => Text = text;
}
