using AiSupport.Api.Features.Chat;

namespace AiSupport.UnitTests.Chat;

public sealed class CitationsTests
{
    private static readonly ChatSource[] Sources =
    [
        new(1, Guid.NewGuid(), "faq.txt", 0, 0.7f),
        new(2, Guid.NewGuid(), "returns.txt", 1, 0.6f),
        new(3, Guid.NewGuid(), "faq.txt", 2, 0.55f),
    ];

    [Theory]
    [InlineData("Returns within 30 days [2].", new[] { 2 })]
    [InlineData("Yes [1]. Refunds take 5 days [2][3].", new[] { 1, 2, 3 })]
    [InlineData("Both apply [1, 3].", new[] { 1, 3 })]
    [InlineData("Both apply [1,2].", new[] { 1, 2 })]
    [InlineData("No citation here.", new int[0])]
    [InlineData("Invented source [7] and text in brackets [see above].", new int[0])]   // only real source numbers
    public void Finds_cited_source_numbers(string answer, int[] expected)
    {
        Assert.Equal(expected.Order(), Citations.Find(answer, Sources).Order());
    }

    [Fact]
    public void MarkCited_flags_only_cited_sources_and_keeps_order()
    {
        var marked = ChatSource.MarkCited(Sources, "See [3].");

        Assert.Equal([false, false, true], marked.Select(s => s.Cited));
        Assert.Equal([1, 2, 3], marked.Select(s => s.Number));
    }
}
