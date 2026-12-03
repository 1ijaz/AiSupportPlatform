using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// One chunk of a document's text (6.4): the unit that gets embedded, searched and (Phase 7) pasted into prompts.
// Id is ALSO the id of its vector in Qdrant, which links a search hit back to this row and its text.
// Qdrant holds only the vector + ids; the text lives here (one source of truth, protected by the tenant filter).
public sealed class DocumentChunk : ITenantOwned
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext
    public Guid DocumentId { get; private set; }

    // Position in the document: 0, 1, 2... and where it starts in DocumentContent.Text (for citations).
    public int Index { get; private set; }
    public int StartOffset { get; private set; }

    public string Text { get; private set; }

    public DocumentChunk(Guid documentId, int index, int startOffset, string text)
    {
        DocumentId = documentId;
        Index = index;
        StartOffset = startOffset;
        Text = text;
    }
}
