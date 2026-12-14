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
    public void Only_short_factual_specs_are_shown(string spec, bool expected) =>
        Assert.Equal(expected, WebSearchTools.UsefulSpec(spec));

    [Fact]
    public void Marketing_paragraphs_are_not_specs() =>
        Assert.False(WebSearchTools.UsefulSpec("Exceptional craftsmanship: " + new string('x', WebSearchTools.MaxSpecLength)));
}
