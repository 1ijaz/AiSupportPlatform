using AiSupport.Api.Features.WebSearch;

namespace AiSupport.UnitTests.WebSearch;

public sealed class WebSearchToolsTests
{
    [Theory]
    [InlineData("from £55.53/mo for 36 mos or £3,299.00", "from [price]/mo for 36 mos or [price]")]   // seen on a live page
    [InlineData("Now $1,899.99, was $2,249.99", "Now [price], was [price]")]
    [InlineData("Price: 559.00 EUR incl. VAT", "Price: [price] incl. VAT")]
    [InlineData("Rs. 39,999 or ₹ 41,999", "[price] or [price]")]
    [InlineData("PKR 129,999 with free delivery", "[price] with free delivery")]
    [InlineData("A 6.6 inch screen, 5000 mAh battery, 8 GB RAM, 256GB storage, 120 Hz", "A 6.6 inch screen, 5000 mAh battery, 8 GB RAM, 256GB storage, 120 Hz")]
    [InlineData("Model DA14260, Core Ultra 7 155H, 2024 edition", "Model DA14260, Core Ultra 7 155H, 2024 edition")]
    public void Amounts_in_page_text_are_masked_but_specs_are_kept(string text, string expected) =>
        Assert.Equal(expected, WebSearchTools.MaskPrices(text));

    [Fact]
    public void Query_words_keep_names_and_model_numbers_and_drop_filler()
    {
        Assert.Equal(["galaxy", "a55"], WebSearchTools.QueryWords("What is the price of the Galaxy A55?"));
        Assert.Equal(["dell", "xps", "14"], WebSearchTools.QueryWords("Dell XPS 14 specifications"));
        Assert.Equal(["dell", "xps", "14"], WebSearchTools.QueryWords("Dell XPS 14 specifications price availability"));
    }

    [Fact]
    public void Results_unrelated_to_the_question_are_dropped_and_the_best_come_first()
    {
        // Seen live: one site: query per website, so samsung.com returned monitors for a Dell laptop question.
        WebSearchResult[] hits =
        [
            new("https://www.samsung.com/co/monitors/ur55-28-inch/", "Monitor UHD de 28\" con panel IPS", ""),
            new("https://www.dell.com/en-us/shop/laptops/xps-13", "XPS 13 Laptop | Dell USA", "Thin and light."),
            new("https://www.samsung.com/us/monitors/m80d/", "Smart Monitor M8 | Samsung US", ""),
            new("https://www.dell.com/en-us/shop/laptop-computers/spd/xps14da14260", "XPS 14-inch Laptop | Dell USA", ""),
        ];

        var ranked = WebSearchTools.RankByRelevance(hits, "Dell XPS 14 specifications");

        Assert.Equal([hits[3].Url, hits[1].Url], ranked.Select(h => h.Url));
    }

    [Fact]
    public void Nothing_relevant_means_no_results_and_no_words_keeps_them_all()
    {
        WebSearchResult[] hits = [new("https://www.samsung.com/us/monitors/m80d/", "Smart Monitor M8", "")];

        Assert.Empty(WebSearchTools.RankByRelevance(hits, "Dell XPS 14"));
        Assert.Single(WebSearchTools.RankByRelevance(hits, "price specs"));
        Assert.Empty(WebSearchTools.RankByRelevance([], "Dell XPS 14"));
    }

    [Theory]
    [InlineData("Processor: Intel Core Ultra 7 155H", true)]
    [InlineData("Memory: 16 GB LPDDR5X", true)]
    [InlineData("Power through your day. And your night.: } }", false)]   // seen live on dell.com
    [InlineData("Expert Insights: .rwp-ic-slides-group { flex-wrap: wrap }", false)]   // seen live on dell.com
    [InlineData("8 GB RAM", true)]
    [InlineData("gtin13: 0", false)]   // seen live on priceoye.pk
    [InlineData("mpn: SM-A556E", false)]
    public void Only_short_factual_specs_are_shown(string spec, bool expected) =>
        Assert.Equal(expected, WebSearchTools.UsefulSpec(spec));

    [Fact]
    public void Marketing_paragraphs_are_not_specs() =>
        Assert.False(WebSearchTools.UsefulSpec("Exceptional craftsmanship: " + new string('x', WebSearchTools.MaxSpecLength)));

    [Fact]
    public void Passages_with_the_product_name_and_specs_beat_marketing_text()
    {
        var words = WebSearchTools.QueryWords("Dell XPS 14 specifications");
        var specs = WebSearchTools.PassageScore("XPS 14: Intel Core Ultra 7, 16 GB LPDDR5X, 512 GB SSD, 14\" 2.8K OLED, 1.36 kg", words);
        var marketing = WebSearchTools.PassageScore("The XPS 14 delivers beauty without fragility and innovation without compromise.", words);
        var unrelated = WebSearchTools.PassageScore("Free shipping on orders over 50. 16 GB, 512 GB.", words);

        Assert.True(specs > marketing, $"{specs} vs {marketing}");
        Assert.Equal(0, unrelated);   // none of the question's words: never picked, however many specs
    }

    [Fact]
    public void At_most_two_passages_come_from_one_page()
    {
        var text = string.Join("\n\n", Enumerable.Range(1, 8).Select(i =>
            $"Zeta Phone 9 variant {i}: 8 GB RAM, 256 GB storage, 6.7 inch screen, 5000 mAh battery. " + new string('x', 500)));
        var long1 = new ExtractedPage("https://a.example/z9", "Zeta Phone 9", [], text);
        var short2 = new ExtractedPage("https://b.example/z9", "Zeta Phone 9", [], "Zeta Phone 9 review: a 5000 mAh battery that lasts.");
        (int, WebSearchResult, ExtractedPage?)[] pages =
        [
            (1, new WebSearchResult(long1.Url, long1.Title, ""), long1),
            (2, new WebSearchResult(short2.Url, short2.Title, ""), short2),
            (3, new WebSearchResult("https://c.example/z9", "Zeta Phone 9", ""), null),
        ];

        var passages = WebSearchTools.BestPassages("Zeta Phone 9 specs", pages, 3);

        Assert.Equal(3, passages.Count);
        Assert.Equal(2, passages.Count(p => p.Source == 1));
        Assert.Contains(passages, p => p.Source == 2);
    }

    private static System.Text.Json.JsonElement Result(string json) => System.Text.Json.JsonDocument.Parse(json).RootElement;

    private const string TwoSources = """
        {"sources":[
          {"source":1,"title":"XPS 14","url":"https://www.dell.com/xps-14","products":["XPS 14; price 1899.99 USD"]},
          {"source":2,"title":"Review","url":"https://www.notebookcheck.net/xps-14","products":[]},
          {"source":3,"title":"Unrelated","url":"https://www.dell.com/other","products":[]}],
         "passages":[{"source":2,"text":"XPS 14: 16 GB"}]}
        """;

    [Fact]
    public void An_answer_without_a_link_gets_the_sources_it_could_have_used()
    {
        var line = WebSearchTools.MissingSourceLine([Result(TwoSources)], "The XPS 14 costs 1899.99 USD.");

        // Source 1 (product data) and 2 (a passage); 3 gave nothing to the answer.
        Assert.Equal("\n\nSources: https://www.dell.com/xps-14, https://www.notebookcheck.net/xps-14", line);
    }

    [Fact]
    public void Nothing_is_added_when_the_answer_has_a_link_or_the_search_gave_nothing()
    {
        Assert.Null(WebSearchTools.MissingSourceLine([Result(TwoSources)], "See https://www.dell.com/xps-14 for details."));
        Assert.Null(WebSearchTools.MissingSourceLine([Result("""{"sources":[],"passages":[],"note":"Nothing found"}""")], "Not found."));
        Assert.Null(WebSearchTools.MissingSourceLine([], "Hello"));
        Assert.Null(WebSearchTools.MissingSourceLine([Result("\"already called\"")], "Hello"));
    }
}
