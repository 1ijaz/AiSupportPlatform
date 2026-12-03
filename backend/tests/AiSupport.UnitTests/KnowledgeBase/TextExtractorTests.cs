using System.Text;
using AiSupport.Api.Domain;
using AiSupport.Api.Features.KnowledgeBase.Extraction;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace AiSupport.UnitTests.KnowledgeBase;

// Real files built in code (no binary fixtures in the repo), run through the real extractors.
public sealed class TextExtractorTests
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // ── Builders ────────────────────────────────────────────────────────────

    private static MemoryStream Pdf(params string[][] pagesOfLines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var lines in pagesOfLines)
        {
            var page = builder.AddPage(595, 842);   // A4 in points
            var y = 780.0;
            foreach (var line in lines)
            {
                page.AddText(line, 12, new PdfPoint(50, y), font);
                y -= 20;
            }
        }
        return new MemoryStream(builder.Build());
    }

    private static MemoryStream Docx(Action<Body> fill)
    {
        var stream = new MemoryStream();
        using (var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = word.AddMainDocumentPart();
            main.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(new Body());
            fill(main.Document.Body!);
        }
        stream.Position = 0;
        return stream;
    }

    private static Paragraph P(params OpenXmlElement[] runContent) => new(new Run(runContent));
    private static Paragraph P(string text) => P(new Text(text));

    // ── TXT ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Txt_strips_the_bom_and_normalizes_line_endings_and_blank_lines()
    {
        var bytes = Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes("Returns  \r\n\r\n\r\n\r\nWithin 30 days.\r\n\u0007Café ok\r\n"))
            .ToArray();

        var result = await new TxtExtractor().ExtractAsync(new MemoryStream(bytes), _ct);

        Assert.Equal("Returns\n\nWithin 30 days.\nCafé ok", result.Text);
        Assert.Null(result.PageCount);
    }

    [Fact]
    public async Task Whitespace_only_text_is_rejected()
    {
        var ex = await Assert.ThrowsAsync<DocumentProcessingException>(
            () => new TxtExtractor().ExtractAsync(new MemoryStream(" \n\t\n"u8.ToArray()), _ct));

        Assert.Equal("The document doesn't contain any text.", ex.Message);
    }

    [Fact]
    public void Text_above_the_size_cap_is_rejected()
    {
        var huge = new string('a', DocumentContent.MaxCharacters + 1);

        Assert.Throws<DocumentProcessingException>(() => TextNormalizer.Normalize(huge));
    }

    // ── PDF ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Pdf_text_comes_out_page_by_page_in_reading_order()
    {
        using var pdf = Pdf(
            ["Return Policy", "Unworn shoes can be returned within 30 days."],
            ["Refunds", "Refunds take 5 business days."]);

        var result = await new PdfExtractor().ExtractAsync(pdf, _ct);

        Assert.Equal(2, result.PageCount);
        Assert.Contains("Unworn shoes can be returned within 30 days.", result.Text);
        Assert.Contains("Refunds take 5 business days.", result.Text);
        Assert.True(result.Text.IndexOf("Return Policy", StringComparison.Ordinal)
                    < result.Text.IndexOf("Refunds take", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Pdf_without_any_text_is_reported_as_probably_scanned()
    {
        using var blank = Pdf([]);   // one page, nothing drawn: like a scan without a text layer

        var ex = await Assert.ThrowsAsync<DocumentProcessingException>(() => new PdfExtractor().ExtractAsync(blank, _ct));

        Assert.Contains("probably scanned", ex.Message);
    }

    [Fact]
    public async Task Damaged_pdf_gives_a_clear_error_not_a_crash()
    {
        using var damaged = new MemoryStream("%PDF-1.7\nthis is not really a pdf\n"u8.ToArray());

        var ex = await Assert.ThrowsAsync<DocumentProcessingException>(() => new PdfExtractor().ExtractAsync(damaged, _ct));

        Assert.Contains("damaged", ex.Message);
        Assert.NotNull(ex.InnerException);   // the parser's own exception is kept for the logs
    }

    // ── DOCX ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Docx_keeps_paragraphs_tabs_and_table_cells_as_lines()
    {
        using var docx = Docx(body =>
        {
            body.Append(P("Return Policy"));
            body.Append(P(new Text("Window:"), new TabChar(), new Text("30 days")));
            body.Append(new Table(new TableRow(
                new TableCell(P("Sale items")),
                new TableCell(P("Exchange only")))));
        });

        var result = await new DocxExtractor().ExtractAsync(docx, _ct);

        Assert.Equal("Return Policy\nWindow:\t30 days\nSale items\nExchange only", result.Text);
    }

    [Fact]
    public async Task Damaged_docx_gives_a_clear_error()
    {
        using var damaged = new MemoryStream([0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4, 5]);   // ZIP header, then garbage

        var ex = await Assert.ThrowsAsync<DocumentProcessingException>(() => new DocxExtractor().ExtractAsync(damaged, _ct));

        Assert.Contains("damaged", ex.Message);
    }

    // ── Resolver ────────────────────────────────────────────────────────────

    [Fact]
    public void Resolver_picks_the_extractor_for_each_kind()
    {
        var resolver = new TextExtractorResolver([new TxtExtractor(), new PdfExtractor(), new DocxExtractor()]);

        Assert.IsType<PdfExtractor>(resolver.For(DocumentKind.Pdf));
        Assert.IsType<DocxExtractor>(resolver.For(DocumentKind.Docx));
        Assert.IsType<TxtExtractor>(resolver.For(DocumentKind.Txt));
    }
}
