using System.IO.Packaging;
using System.Text;
using AiSupport.Api.Domain;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace AiSupport.Api.Features.KnowledgeBase.Extraction;

// Word (.docx) text with Microsoft's Open XML SDK. A .docx is a ZIP of XML files; the text lives in
// word/document.xml as paragraphs (<w:p>) made of runs (<w:r>) of text (<w:t>).
// Every paragraph becomes one line, including paragraphs inside table cells (one cell per line).
// Headers, footers, comments and tracked deletions are deliberately skipped: they're rarely useful answers.
public sealed class DocxExtractor : ITextExtractor
{
    // ZIP BOMB protection: a tiny .docx can decompress to gigabytes of XML. The SDK stops reading a part once
    // it exceeds this many characters.
    private const long MaxCharactersInPart = 20_000_000;

    public DocumentKind Kind => DocumentKind.Docx;

    public Task<ExtractedText> ExtractAsync(Stream content, CancellationToken cancellationToken)
    {
        try
        {
            using var word = WordprocessingDocument.Open(content, isEditable: false,
                new OpenSettings { MaxCharactersInPart = MaxCharactersInPart });
            var body = word.MainDocumentPart?.Document?.Body
                ?? throw new DocumentProcessingException("This Word document has no body text.");

            var builder = new StringBuilder();
            foreach (var paragraph in body.Descendants<Paragraph>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                builder.Append(ParagraphText(paragraph)).Append('\n');
            }

            return Task.FromResult(new ExtractedText(TextNormalizer.Normalize(builder.ToString()), PageCount: null));
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FileFormatException
                                       or InvalidOperationException or System.Xml.XmlException)
        {
            throw new DocumentProcessingException("This Word document is damaged or too large to read.", ex);
        }
    }

    // InnerText would glue "Hello" + <tab/> + "world" into "Helloworld"; walk the runs to keep tabs and breaks.
    private static string ParagraphText(Paragraph paragraph)
    {
        var text = new StringBuilder();
        foreach (var element in paragraph.Descendants())
        {
            switch (element)
            {
                case Text t: text.Append(t.Text); break;
                case TabChar: text.Append('\t'); break;
                case Break or CarriageReturn: text.Append('\n'); break;
            }
        }
        return text.ToString();
    }
}
