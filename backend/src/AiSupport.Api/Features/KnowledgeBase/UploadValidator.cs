using System.IO.Compression;
using System.Text;
using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.KnowledgeBase;

public static class DocumentLimits
{
    public const long MaxFileBytes = 10 * 1024 * 1024;   // 10 MB: plenty for policies/FAQs, bounded processing time
    public const string AllowedExtensions = ".txt, .pdf, .docx";
}

// Decides whether an uploaded file is what it claims to be. UPLOAD SECURITY in layers:
//   1. size limit             → no 2 GB "PDF" filling the disk or memory
//   2. extension allow-list   → only types we can extract text from
//   3. MAGIC BYTES            → the content must match the extension. A renamed .exe called "policy.pdf"
//                               doesn't start with "%PDF-", so it's rejected.
// The browser's Content-Type header is NOT checked: the client chooses it freely, so it proves nothing.
// Throws DomainValidationException (→ 400 with the message under "File") on any problem.
public static class UploadValidator
{
    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();
    private static readonly byte[] ZipSignature = [0x50, 0x4B, 0x03, 0x04];        // "PK\x03\x04": DOCX is a ZIP
    private static readonly byte[] OleSignature = [0xD0, 0xCF, 0x11, 0xE0];        // old .doc / encrypted Office files

    public static DocumentKind Validate(string fileName, Stream content)
    {
        if (content.Length == 0)
            throw Invalid("The file is empty.");
        if (content.Length > DocumentLimits.MaxFileBytes)
            throw Invalid($"The file is larger than {DocumentLimits.MaxFileBytes / (1024 * 1024)} MB.");

        var kind = DocumentKindExtensions.FromExtension(fileName)
            ?? throw Invalid($"Only {DocumentLimits.AllowedExtensions} files are supported.");

        content.Position = 0;
        try
        {
            switch (kind)
            {
                case DocumentKind.Pdf: ValidatePdf(content); break;
                case DocumentKind.Docx: ValidateDocx(content); break;
                case DocumentKind.Txt: ValidateText(content); break;
            }
        }
        finally
        {
            content.Position = 0;   // leave the stream ready for saving
        }
        return kind;
    }

    private static void ValidatePdf(Stream content)
    {
        // The PDF spec allows a little junk before the header; real files put it at byte 0.
        var head = ReadHead(content, 1024);
        if (head.AsSpan().IndexOf(PdfSignature) < 0)
            throw Invalid("This file has a .pdf name but isn't a PDF.");
    }

    private static void ValidateDocx(Stream content)
    {
        var head = ReadHead(content, 4);
        if (head.AsSpan().StartsWith(OleSignature))
            throw Invalid("Old .doc files and password-protected documents aren't supported. Save it as a normal .docx.");
        if (!head.AsSpan().StartsWith(ZipSignature))
            throw Invalid("This file has a .docx name but isn't a Word document.");

        // A ZIP isn't necessarily a Word file: check for the parts every .docx has. Reading the central
        // directory (the list of entries) doesn't decompress anything, so this is cheap and bomb-safe.
        content.Position = 0;
        try
        {
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            var names = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!names.Contains("[Content_Types].xml") || !names.Contains("word/document.xml"))
                throw Invalid("This file has a .docx name but isn't a Word document.");
        }
        catch (InvalidDataException)
        {
            throw Invalid("This .docx file is damaged.");
        }
    }

    private static void ValidateText(Stream content)
    {
        // Must be readable text: UTF-8 (optionally with a BOM) and no NUL bytes, which only binary files contain.
        // The strict decoder throws on invalid byte sequences instead of silently inserting '�'.
        using var buffer = new MemoryStream();
        content.CopyTo(buffer);
        var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        if (bytes.IndexOf((byte)0) >= 0)
            throw Invalid("This file has a .txt name but contains binary data.");
        try
        {
            _ = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetCharCount(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw Invalid("Text files must be saved as UTF-8.");
        }
    }

    private static byte[] ReadHead(Stream content, int count)
    {
        content.Position = 0;
        var head = new byte[(int)Math.Min(count, content.Length)];
        content.ReadExactly(head);
        return head;
    }

    private static DomainValidationException Invalid(string message) => new("File", message);
}
