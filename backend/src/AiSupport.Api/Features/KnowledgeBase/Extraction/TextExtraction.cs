using System.Text;
using System.Text.RegularExpressions;
using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.KnowledgeBase.Extraction;

// TEXT EXTRACTION: turn a stored file into plain text, the raw material for RAG. Later phases split this text
// into chunks, turn each chunk into an embedding (a vector of numbers capturing meaning) and search them.
// Garbage in, garbage out: what's extracted here is exactly what the assistant will be able to "know".
public interface ITextExtractor
{
    DocumentKind Kind { get; }

    // Throws DocumentProcessingException for problems with the FILE (empty, scanned, damaged, encrypted, too long);
    // those are shown to the user. Anything else is a bug.
    Task<ExtractedText> ExtractAsync(Stream content, CancellationToken cancellationToken);
}

public sealed record ExtractedText(string Text, int? PageCount);

// A document that can't be turned into usable text. Expected and user-facing (it's stored as the
// document's Error), unlike unexpected exceptions which indicate bugs.
public sealed class DocumentProcessingException(string message, Exception? inner = null) : Exception(message, inner);

// Picks the extractor for a document's kind. Extractors are registered as ITextExtractor in DI; adding a
// format (e.g. .html) means adding one class, nothing else changes.
public sealed class TextExtractorResolver(IEnumerable<ITextExtractor> extractors)
{
    private readonly Dictionary<DocumentKind, ITextExtractor> _byKind = extractors.ToDictionary(e => e.Kind);

    public ITextExtractor For(DocumentKind kind) =>
        _byKind.TryGetValue(kind, out var extractor)
            ? extractor
            : throw new InvalidOperationException($"No text extractor registered for {kind}.");
}

// Cleans extracted text the same way for every format, so later chunking sees consistent input.
public static partial class TextNormalizer
{
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if (c == '\n' || c == '\t')
                builder.Append(c);
            else if (c == ' ')
                builder.Append(' ');               // non-breaking space → normal space
            else if (!char.IsControl(c))
                builder.Append(c);                 // drop other control characters (PDFs are full of them)
        }

        var cleaned = TrailingSpaces().Replace(builder.ToString(), "\n");   // spaces at line ends carry no meaning
        cleaned = BlankLines().Replace(cleaned, "\n\n");                     // keep paragraph breaks, not page-sized gaps
        cleaned = cleaned.Trim();

        if (cleaned.Length == 0)
            throw new DocumentProcessingException("The document doesn't contain any text.");
        if (cleaned.Length > DocumentContent.MaxCharacters)
            throw new DocumentProcessingException(
                $"The document has more than {DocumentContent.MaxCharacters:N0} characters of text. Split it into smaller files.");
        return cleaned;
    }

    [GeneratedRegex(@"[ \t]+\n")]
    private static partial Regex TrailingSpaces();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();
}
