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
    }
}
