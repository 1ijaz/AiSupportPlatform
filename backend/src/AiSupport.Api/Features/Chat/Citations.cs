using System.Text.RegularExpressions;

namespace AiSupport.Api.Features.Chat;

// CITATIONS: the prompt asks the model to mark facts with the number of the source they came from ("… 30 days [1].").
// After the answer is complete, the numbers it actually used are read back, so the UI can show "based on: faq.pdf"
// for what the answer relied on, rather than everything that was retrieved.
// Only numbers of sources that were really in the prompt count: a model may invent "[7]" when there were 3 sources.
public static partial class Citations
{
    public static IReadOnlySet<int> Find(string answer, IReadOnlyCollection<ChatSource> sources)
    {
        var valid = sources.Select(s => s.Number).ToHashSet();
        var cited = new HashSet<int>();
        foreach (Match match in CitationPattern().Matches(answer))
            foreach (var part in match.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries))
                if (int.TryParse(part, out var number) && valid.Contains(number))
                    cited.Add(number);
        return cited;
    }

    // [1] · [2, 3] · [1,2]
    [GeneratedRegex(@"\[(\d+(?:\s*,\s*\d+)*)\]")]
    private static partial Regex CitationPattern();
}
