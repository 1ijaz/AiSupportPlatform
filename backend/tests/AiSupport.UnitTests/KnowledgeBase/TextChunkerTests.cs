using System.ComponentModel.DataAnnotations;
using System.Text;
using AiSupport.Api.Features.KnowledgeBase.Chunking;

namespace AiSupport.UnitTests.KnowledgeBase;

public sealed class TextChunkerTests
{
    private static TextChunker Chunker(int size = 200, int overlap = 0) =>
        new(new ChunkingSettings { ChunkSize = size, ChunkOverlap = overlap });

    // "Sentence 01 is here." ... each sentence is exactly 20 characters.
    private static string Sentences(int count, string separator = " ") =>
        string.Join(separator, Enumerable.Range(1, count).Select(i => $"Sentence {i:00} is here."));

    [Fact]
    public void Short_text_is_a_single_chunk()
    {
        var chunks = Chunker().Split("Unworn shoes can be returned within 30 days.");

        var chunk = Assert.Single(chunks);
        Assert.Equal(new TextChunk(0, 0, "Unworn shoes can be returned within 30 days."), chunk);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\n\t ")]
    public void Empty_or_whitespace_text_gives_no_chunks(string text) =>
        Assert.Empty(Chunker().Split(text));

    [Fact]
    public void Text_exactly_at_the_size_limit_is_one_chunk()
    {
        var text = new string('a', 199) + ".";

        Assert.Single(Chunker(size: 200).Split(text));
    }

    [Fact]
    public void Paragraph_breaks_are_preferred_over_line_breaks_and_sentence_ends()
    {
        // Paragraph 1 is 120 chars (inside the second half of a 200-char chunk). Paragraph 2 starts with a heading
        // line, so a single line break and sentence ends also sit before the 200 limit: the blank line must win.
        var paragraph1 = new string('x', 109) + " ends here.";
        var paragraph2 = "Refunds\n" + Sentences(10);
        var text = paragraph1 + "\n\n" + paragraph2;

        var chunks = Chunker(size: 200).Split(text);

        Assert.Equal(paragraph1, chunks[0].Text);
        Assert.StartsWith("Refunds\nSentence 01", chunks[1].Text);
        Assert.Equal(text.IndexOf("Refunds", StringComparison.Ordinal), chunks[1].StartOffset);
    }

    [Fact]
    public void Sentence_ends_are_preferred_over_spaces()
    {
        var chunks = Chunker(size: 200).Split(Sentences(20));

        Assert.All(chunks, c => Assert.EndsWith(".", c.Text));
        Assert.All(chunks, c => Assert.StartsWith("Sentence", c.Text));
    }

    [Fact]
    public void Words_are_never_cut_in_half()
    {
        var words = string.Join(" ", Enumerable.Range(0, 300).Select(i => $"word{i}"));

        var chunks = Chunker(size: 200, overlap: 50).Split(words);

        var vocabulary = words.Split(' ').ToHashSet();
        Assert.All(chunks, c => Assert.All(c.Text.Split(' '), w => Assert.Contains(w, vocabulary)));
    }

    [Fact]
    public void A_word_longer_than_a_chunk_is_hard_cut()
    {
        var url = "https://example.com/" + new string('a', 480);

        var chunks = Chunker(size: 200).Split(url);

        Assert.Equal(3, chunks.Count);
        Assert.Equal(url, string.Concat(chunks.Select(c => c.Text)));
        Assert.All(chunks, c => Assert.True(c.Text.Length <= 200));
    }

    [Fact]
    public void A_hard_cut_never_splits_an_emoji()
    {
        var text = new string('a', 199) + "😀" + new string('b', 100);   // the emoji is 2 chars at index 199–200

        var chunks = Chunker(size: 200).Split(text);

        Assert.All(chunks, c => Assert.False(char.IsHighSurrogate(c.Text[^1])));
        Assert.All(chunks, c => Assert.False(char.IsLowSurrogate(c.Text[0])));
        Assert.Equal(text, string.Concat(chunks.Select(c => c.Text)));
    }

    [Fact]
    public void Consecutive_chunks_overlap_by_roughly_the_configured_amount()
    {
        var text = Sentences(40);

        var chunks = Chunker(size: 200, overlap: 60).Split(text);

        Assert.True(chunks.Count > 2);
        for (var i = 1; i < chunks.Count; i++)
        {
            var previousEnd = chunks[i - 1].StartOffset + chunks[i - 1].Text.Length;
            var shared = previousEnd - chunks[i].StartOffset;
            Assert.InRange(shared, 40, 60);   // ≤ overlap; a little less after snapping forward to a word start
            Assert.EndsWith(text[chunks[i].StartOffset..previousEnd], chunks[i - 1].Text);
        }
    }

    [Fact]
    public void Without_overlap_chunks_do_not_share_text()
    {
        var chunks = Chunker(size: 200, overlap: 0).Split(Sentences(40));

        for (var i = 1; i < chunks.Count; i++)
            Assert.True(chunks[i].StartOffset >= chunks[i - 1].StartOffset + chunks[i - 1].Text.Length);
    }

    [Fact]
    public void Output_is_deterministic()
    {
        var text = Sentences(100, "\n");

        Assert.Equal(Chunker(overlap: 40).Split(text), Chunker(overlap: 40).Split(text));
    }

    // Generated texts of every shape (long words, many spaces, newlines, punctuation) must all obey the rules.
    [Theory]
    [InlineData(200, 0)]
    [InlineData(200, 99)]
    [InlineData(300, 50)]
    [InlineData(1200, 200)]
    public void Invariants_hold_for_random_texts(int size, int overlap)
    {
        var random = new Random(12345);
        var chunker = Chunker(size, overlap);

        for (var run = 0; run < 50; run++)
        {
            var text = RandomText(random, random.Next(0, 6000));
            var chunks = chunker.Split(text);

            var covered = new bool[text.Length];
            var previousStart = -1;
            for (var i = 0; i < chunks.Count; i++)
            {
                var c = chunks[i];
                Assert.Equal(i, c.Index);
                Assert.True(c.StartOffset > previousStart, "chunks move forward");
                Assert.InRange(c.Text.Length, 1, size);
                Assert.Equal(text.Substring(c.StartOffset, c.Text.Length), c.Text);   // offsets point at the real text
                Assert.False(char.IsWhiteSpace(c.Text[0]) || char.IsWhiteSpace(c.Text[^1]), "chunks are trimmed");
                previousStart = c.StartOffset;
                for (var k = 0; k < c.Text.Length; k++)
                    covered[c.StartOffset + k] = true;
            }

            for (var k = 0; k < text.Length; k++)
                Assert.True(covered[k] || char.IsWhiteSpace(text[k]), $"character {k} is in some chunk");
        }
    }

    private static string RandomText(Random random, int length)
    {
        string[] pieces = ["a", "word", "returns", "Refund", ".", "!", "?", ",", " ", " ", " ", "  ", "\n", "\n\n", "é", "😀"];
        var builder = new StringBuilder();
        while (builder.Length < length)
            builder.Append(random.Next(20) == 0
                ? new string('z', random.Next(1, 400))   // occasional very long "word"
                : pieces[random.Next(pieces.Length)]);
        return builder.ToString();
    }

    [Theory]
    [InlineData(1200, 200, true)]
    [InlineData(1200, 599, true)]
    [InlineData(1200, 600, false)]   // overlap must be < half the size
    [InlineData(100, 0, false)]      // size below the minimum
    public void Settings_are_validated(int size, int overlap, bool valid)
    {
        var settings = new ChunkingSettings { ChunkSize = size, ChunkOverlap = overlap };
        var results = new List<ValidationResult>();

        Assert.Equal(valid, Validator.TryValidateObject(settings, new ValidationContext(settings), results, validateAllProperties: true));
    }
}
