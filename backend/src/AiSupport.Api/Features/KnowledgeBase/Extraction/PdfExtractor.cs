using AiSupport.Api.Domain;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace AiSupport.Api.Features.KnowledgeBase.Extraction;

// PDF text with PdfPig (pure .NET, no native dependencies).
//
// A PDF isn't a text document: it's drawing instructions ("put glyph 'R' at x=72, y=700"). Extraction rebuilds
// words and lines from glyph positions, so the result is never perfect (columns, headers, tables).
// ContentOrderTextExtractor follows the order the content was written in, which keeps paragraphs together and
// inserts line breaks where the text visually moves down, better than a raw glyph dump (page.Text).
//
// A SCANNED PDF is just pictures of pages: there are no glyphs, so no text. That needs OCR, which is out of
// scope; we report it clearly instead of storing an empty document.
public sealed class PdfExtractor : ITextExtractor
{
    public const int MaxPages = 500;

    public DocumentKind Kind => DocumentKind.Pdf;

    public Task<ExtractedText> ExtractAsync(Stream content, CancellationToken cancellationToken)
    {
        try
        {
            using var pdf = PdfDocument.Open(content);
            if (pdf.NumberOfPages > MaxPages)
                throw new DocumentProcessingException($"The PDF has {pdf.NumberOfPages} pages; the limit is {MaxPages}.");

            var pages = new List<string>(pdf.NumberOfPages);
            foreach (var page in pdf.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();   // big PDFs can take a while; honour shutdown
                pages.Add(ContentOrderTextExtractor.GetText(page));
            }

            var text = string.Join("\n\n", pages);
            if (string.IsNullOrWhiteSpace(text))
                throw new DocumentProcessingException(
                    "No text found in this PDF. It's probably scanned (pictures of pages), which needs OCR and isn't supported.");

            return Task.FromResult(new ExtractedText(TextNormalizer.Normalize(text), pdf.NumberOfPages));
        }
        catch (PdfDocumentEncryptedException ex)
        {
            throw new DocumentProcessingException("This PDF is password-protected. Upload an unprotected copy.", ex);
        }
        // Malformed PDFs make parsers throw all sorts of exception types (format, font, compression, stack depth,
        // sometimes plain InvalidOperation). From the user's point of view they all mean the same thing; the
        // original exception is kept as InnerException for the logs.
        catch (Exception ex) when (ex is not DocumentProcessingException and not OperationCanceledException)
        {
            throw new DocumentProcessingException("This PDF is damaged or uses features that can't be read.", ex);
        }
    }
}
