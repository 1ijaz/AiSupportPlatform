using System.Net;
using AiSupport.Api.Features.WebSearch;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AiSupport.UnitTests.WebSearch;

public sealed class SafeWebFetcherTests
{
    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("151.101.1.69", true)]
    [InlineData("2606:4700::6810:84e5", true)]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]   // cloud metadata service
    [InlineData("100.64.0.1", false)]        // carrier-grade NAT
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]  // IPv4-mapped loopback
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("64:ff9b::a00:1", false)]   // NAT64 to 10.0.0.1
    [InlineData("2002:a00:1::", false)]      // 6to4 embedding 10.0.0.1
    public void Only_public_internet_addresses_may_be_reached(string address, bool isPublic) =>
        Assert.Equal(isPublic, SafeWebFetcher.IsPublicAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("https://www.samsung.com/in/a55/", true)]
    [InlineData("http://www.dell.com/", true)]
    [InlineData("https://8.8.8.8/", true)]
    [InlineData("https://localhost/", false)]
    [InlineData("http://api.localhost/", false)]
    [InlineData("http://127.0.0.1/", false)]
    [InlineData("http://[::1]/", false)]
    [InlineData("http://169.254.169.254/latest/meta-data/", false)]
    [InlineData("https://www.samsung.com:8443/", false)]   // non-standard port
    [InlineData("http://www.samsung.com:5080/", false)]
    [InlineData("https://user:pass@www.samsung.com/", false)]
    [InlineData("ftp://www.samsung.com/", false)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    [InlineData("http://intranet/", false)]                  // single-label host
    [InlineData("not a url", false)]
    public void Urls_are_checked_before_anything_is_requested(string url, bool allowed) =>
        Assert.Equal(allowed, SafeWebFetcher.IsAllowedUrl(url, out _));

    [Fact]
    public async Task A_refused_url_is_never_requested()
    {
        using var fetcher = new SafeWebFetcher(Options.Create(new WebSearchSettings()),
            new MemoryCache(new MemoryCacheOptions()), NullLogger<SafeWebFetcher>.Instance);

        Assert.Null(await fetcher.FetchAsync("http://127.0.0.1:5080/api/system/info", TestContext.Current.CancellationToken));
        Assert.Null(await fetcher.FetchAsync("http://localhost/", TestContext.Current.CancellationToken));
    }
}

public sealed class RobotsTxtTests
{
    private const string Robots = """
        # Example
        User-agent: *
        Disallow: /checkout
        Disallow: /search
        Allow: /search/help
        Disallow: /*.pdf$

        User-agent: BadBot
        User-agent: OtherBot
        Disallow: /

        User-agent: AiSupportBot
        Disallow: /account
        """;

    [Theory]
    [InlineData("/smartphones/galaxy-a55/", true)]
    [InlineData("/account/orders", false)]   // our own group applies...
    [InlineData("/checkout", true)]          // ...INSTEAD of "*"
    public void Our_own_group_wins_over_the_star_group(string path, bool allowed) =>
        Assert.Equal(allowed, RobotsTxt.Parse(Robots, "AiSupportBot").IsAllowed(path));

    [Theory]
    [InlineData("/smartphones/galaxy-a55/", true)]
    [InlineData("/checkout/step1", false)]
    [InlineData("/search?q=a55", false)]
    [InlineData("/search/help", true)]           // the longer Allow wins
    [InlineData("/manuals/a55.pdf", false)]      // wildcard + end anchor
    [InlineData("/manuals/a55.pdf?x=1", true)]
    public void The_star_group_applies_to_others(string path, bool allowed) =>
        Assert.Equal(allowed, RobotsTxt.Parse(Robots, "SomeOtherReader").IsAllowed(path));

    [Fact]
    public void Grouped_user_agents_share_rules_and_empty_disallow_allows_everything()
    {
        Assert.False(RobotsTxt.Parse(Robots, "OtherBot").IsAllowed("/anything"));
        Assert.True(RobotsTxt.Parse("User-agent: *\nDisallow:\n", "AiSupportBot").IsAllowed("/anything"));
        Assert.True(RobotsTxt.Parse("", "AiSupportBot").IsAllowed("/anything"));
        Assert.False(RobotsTxt.DisallowAll.IsAllowed("/"));
    }
}

public sealed class WebPageExtractorTests
{
    private const string ProductPage = """
        <html><head>
          <title>Galaxy A55 5G | Samsung Ireland</title>
          <script type="application/ld+json">
          {"@type":"Product","name":"Galaxy A55 5G 256GB Awesome Ice Blue",
           "brand":{"@type":"Brand","name":"Samsung"},
           "sku":["SM-A556BLBCEUB","SM-A556BLBCEUB"],
           "offers":{"@type":"Offer","availability":"https://schema.org/OutOfStock","price":"559.00","priceCurrency":"EUR"},
           "additionalProperty":[{"@type":"PropertyValue","name":"RAM","value":"8","unitText":"GB"},
                                 {"@type":"PropertyValue","name":"Display","value":"6.6 inch Super AMOLED"}]}
          </script>
          <script type="application/ld+json">{"@type":"Product","review":[{"reviewBody":"Great"}]}</script>
          <script type="application/ld+json">{ broken json </script>
        </head><body>
          <header>Shop Support Account</header>
          <nav><a href="/">Home</a> <a href="/phones">Phones</a></nav>
          <main>
            <h1>Galaxy A55 5G</h1>
            <p>Awesome   camera,
               awesome battery.</p>
            <table><tr><th>Battery</th><td>5000 mAh</td></tr><tr><th>Weight</th><td>213 g</td></tr></table>
            <dl><dt>Processor</dt><dd>Exynos 1480</dd></dl>
            <div hidden>Secret promo</div>
            <script>var tracking = 1;</script>
            <form><input value="Subscribe"></form>
          </main>
          <footer>© Samsung</footer>
        </body></html>
        """;

    [Fact]
    public void Product_facts_come_from_the_structured_data()
    {
        var page = WebPageExtractor.Extract(ProductPage, "https://shop.samsung.com/ie/a55");

        Assert.Equal("Galaxy A55 5G | Samsung Ireland", page.Title);
        var product = Assert.Single(page.Products);   // the nameless review block and the broken JSON are skipped
        Assert.Equal("Galaxy A55 5G 256GB Awesome Ice Blue", product.Name);
        Assert.Equal("Samsung", product.Brand);
        Assert.Equal("SM-A556BLBCEUB", product.Sku);
        Assert.Equal("559.00 EUR", product.Price);
        Assert.Equal("out of stock", product.Availability);
        Assert.Equal(["RAM: 8 GB", "Display: 6.6 inch Super AMOLED"], product.Specs);
    }

    [Fact]
    public void Text_is_the_main_content_without_menus_scripts_or_hidden_parts()
    {
        var text = WebPageExtractor.Extract(ProductPage, "https://shop.samsung.com/ie/a55").Text;

        Assert.Contains("Galaxy A55 5G", text);
        Assert.Contains("Awesome camera, awesome battery.", text);   // whitespace collapsed
        Assert.Contains("Battery | 5000 mAh", text);                 // table row
        Assert.Contains("Processor: Exynos 1480", text);             // definition list
        foreach (var noise in new[] { "Home", "Shop Support", "Secret promo", "tracking", "Subscribe", "© Samsung" })
            Assert.DoesNotContain(noise, text);
    }

    [Fact]
    public void Variants_price_ranges_and_graphs_are_understood()
    {
        const string html = """
            <script type="application/ld+json">
            {"@graph":[
              {"@type":"WebPage","name":"Laptops"},
              {"@type":"ProductGroup","name":"XPS 14","hasVariant":[
                {"@type":"Product","name":"XPS 14 16GB/512GB","offers":{"@type":"Offer","price":1499,"priceCurrency":"USD","availability":"InStock"}},
                {"@type":["Product","Thing"],"name":"XPS 14 32GB/1TB","offers":[{"@type":"AggregateOffer","lowPrice":"1,899.00","highPrice":"1999","priceCurrency":"USD"}]}
              ]}
            ]}
            </script><body><p>Laptops</p></body>
            """;

        var products = WebPageExtractor.Extract(html, "https://www.dell.com/xps").Products;

        Assert.Equal(["XPS 14 16GB/512GB: 1499.00 USD, in stock", "XPS 14 32GB/1TB: 1899.00–1999.00 USD, "],
            products.Select(p => $"{p.Name}: {p.Price}, {p.Availability}"));
    }

    [Fact]
    public void A_page_without_structured_data_still_gives_text()
    {
        var page = WebPageExtractor.Extract("<html><body><div>Inspiron 15</div><div>Price: $649</div></body></html>", "https://www.dell.com/x");

        Assert.Empty(page.Products);
        Assert.Equal("Inspiron 15\nPrice: $649", page.Text);
    }
}
