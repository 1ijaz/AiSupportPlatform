using System.IO.Compression;
using System.Text;

namespace AiSupport.IntegrationTests.Infrastructure;

// Small, valid-looking files built in code, so the tests don't depend on binary fixtures in the repo.
public static class TestFiles
{
    public static byte[] Txt(string text = "Returns are accepted within 30 days.") => Encoding.UTF8.GetBytes(text);

    // Only the header matters for upload validation (5.1); real PDFs for text extraction are built in 5.2's tests.
    public static byte[] PdfHeaderOnly() => Encoding.ASCII.GetBytes("%PDF-1.7\n% minimal test file\n%%EOF\n");

    // A ZIP with the two parts every .docx has. With bodyXml, a real (tiny) Word document.
    public static byte[] Docx(string? bodyXml = null, bool includeDocumentPart = true)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "[Content_Types].xml",
                """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
            Write(zip, "_rels/.rels",
                """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
            if (includeDocumentPart)
                Write(zip, "word/document.xml",
                    $"""<?xml version="1.0" encoding="UTF-8"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{bodyXml ?? "<w:p><w:r><w:t>Hello</w:t></w:r></w:p>"}</w:body></w:document>""");
        }
        return buffer.ToArray();
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
