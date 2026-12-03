using System.Text;
using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.KnowledgeBase.Extraction;

// Plain text: decode as UTF-8 (the upload validator already guaranteed valid UTF-8). A UTF-8 byte-order mark,
// which Notepad likes to add, is detected and removed instead of becoming an invisible first character.
public sealed class TxtExtractor : ITextExtractor
{
    public DocumentKind Kind => DocumentKind.Txt;

    public async Task<ExtractedText> ExtractAsync(Stream content, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(content, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync(cancellationToken);
        return new ExtractedText(TextNormalizer.Normalize(text), PageCount: null);
    }
}
