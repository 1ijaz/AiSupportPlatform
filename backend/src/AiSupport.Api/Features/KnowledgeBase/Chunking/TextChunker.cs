using System.ComponentModel.DataAnnotations;

namespace AiSupport.Api.Features.KnowledgeBase.Chunking;

// CHUNKING: split a document's text into small, overlapping pieces before embedding them (Phase 6).
//
// Why not embed the whole document as one vector?
//  • Embedding models have an input limit (measured in tokens); text past it is silently cut off.
//  • One vector per document is a blurry average of everything in it. A question about refunds should match the
//    refund PARAGRAPH, not a 40-page handbook that mentions refunds once.
//  • At answer time we paste the matching chunks into the prompt. Small chunks = only relevant text in the prompt,
//    which is faster on a CPU and leaves the model less to get confused by.
// Why overlap? A sentence that answers a question may straddle a boundary. Repeating the last bit of one chunk at the
// start of the next means each idea appears whole in at least one chunk.
//
// Sizes are in CHARACTERS, not tokens. Tokens are what models count (≈ 4 characters of English each), but counting
// them exactly needs the model's own tokenizer. Characters are deterministic, free, and close enough when the limit
// (8,192 tokens for nomic-embed-text) is far above our chunk size (~300 tokens).
public sealed class ChunkingSettings : IValidatableObject
{
    public const string SectionName = "Ai:Chunking";

    // Target maximum length of a chunk. ~1,200 characters ≈ 300 tokens ≈ two or three paragraphs.
    // Smaller = more precise matches but less context per match; larger = the opposite. Tuned in 7.5.
    [Range(200, 8000)]
    public int ChunkSize { get; init; } = 1200;

    // How many characters at the end of one chunk are repeated at the start of the next.
    [Range(0, 4000)]
    public int ChunkOverlap { get; init; } = 200;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // A chunk ends at a natural boundary somewhere in its second half, so the overlap must fit inside the first
        // half; otherwise the next chunk could start before the previous one and the loop would never finish.
        if (ChunkOverlap >= ChunkSize / 2)
            yield return new ValidationResult(
                $"{nameof(ChunkOverlap)} must be less than half of {nameof(ChunkSize)}.",
                [nameof(ChunkOverlap)]);
    }
}

// One piece of a document. StartOffset is the position in DocumentContent.Text where it begins, so a later
// citation can point back into the original text.
public sealed record TextChunk(int Index, int StartOffset, string Text);

// Splits text into chunks of at most ChunkSize characters, preferring (in order) paragraph breaks, line breaks,
// sentence ends and spaces as cut points, so chunks read naturally and words are never cut in half (unless a single
// "word" is longer than a whole chunk, e.g. a long URL). Pure and deterministic: same input, same chunks.
public sealed class TextChunker(ChunkingSettings settings)
{
    public IReadOnlyList<TextChunk> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var size = settings.ChunkSize;
        var overlap = settings.ChunkOverlap;
        var chunks = new List<TextChunk>();
        var start = SkipWhitespace(text, 0);

        while (start < text.Length)
        {
            var end = start + size >= text.Length
                ? text.Length
                : FindCut(text, minEnd: start + size / 2, maxEnd: start + size);

            var piece = text[start..end].TrimEnd();
            if (piece.Length > 0)
                chunks.Add(new TextChunk(chunks.Count, start, piece));
            if (end >= text.Length)
                break;

            // Step back by the overlap, then forward to the start of a word, so the next chunk never begins mid-word.
            var next = end - overlap;
            if (overlap > 0)
                while (next > 0 && next < end && !char.IsWhiteSpace(text[next - 1]))
                    next++;
            next = SkipWhitespace(text, next);
            start = next > start ? next : SkipWhitespace(text, end);   // always move forward
        }

        return chunks;
    }

    // Returns the exclusive end index of the chunk: the best boundary in [minEnd, maxEnd], searching backwards so the
    // chunk is as long as possible. text[cut] is the first character NOT in the chunk.
    // minEnd ≥ 1 always (it's start + size/2), so text[i - 1] is safe.
    private static int FindCut(string text, int minEnd, int maxEnd)
    {
        // 1. Paragraph break (blank line): cut before the first of the two newlines.
        var cut = LastMatch(text, minEnd, maxEnd, i => text[i] == '\n' && text[i - 1] == '\n');
        if (cut >= 0) return cut - 1;
        // 2. Line break (a heading, a list item, a table row in a PDF).
        cut = LastMatch(text, minEnd, maxEnd, i => text[i] == '\n');
        if (cut >= 0) return cut;
        // 3. End of a sentence: ".", "!" or "?" followed by whitespace.
        cut = LastMatch(text, minEnd, maxEnd, i => char.IsWhiteSpace(text[i]) && text[i - 1] is '.' or '!' or '?');
        if (cut >= 0) return cut;
        // 4. Between words.
        cut = LastMatch(text, minEnd, maxEnd, i => char.IsWhiteSpace(text[i]));
        if (cut >= 0) return cut;
        // 5. No boundary at all: hard cut, but never between the two halves of an emoji/surrogate pair.
        return char.IsLowSurrogate(text[maxEnd]) ? maxEnd - 1 : maxEnd;
    }

    // The highest i in [from, to] matching the predicate, or -1.
    private static int LastMatch(string text, int from, int to, Func<int, bool> isMatch)
    {
        for (var i = to; i >= from; i--)
            if (isMatch(i))
                return i;
        return -1;
    }

    private static int SkipWhitespace(string text, int index)
    {
        while (index < text.Length && char.IsWhiteSpace(text[index]))
            index++;
        return index;
    }
}
