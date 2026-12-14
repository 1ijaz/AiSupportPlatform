using System.Globalization;
using System.Text;
using System.Text.Json;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace AiSupport.Api.Features.WebSearch;

// What a product page says about a product, from its STRUCTURED data (exact values, not text the model has to read).
public sealed record ProductFacts(
    string Name, string? Brand, string? Sku, string? Price, string? Availability, IReadOnlyList<string> Specs);

public sealed record ExtractedPage(string Url, string Title, IReadOnlyList<ProductFacts> Products, string Text);

// Turns raw HTML into what the assistant can use:
//   • Products: most shop and manufacturer pages embed schema.org "Product" data as JSON-LD for search engines
//     (<script type="application/ld+json">): name, brand, SKU, price + currency, availability, sometimes specs.
//     Exact and machine-readable, so prices come from here, not from the model reading text.
//   • Text: the readable main content. Menus, headers, footers, scripts, forms and hidden elements are removed; tables
//     and definition lists become "label: value" lines so spec sheets survive. The model then gets the passages
//     closest to the customer's question (13.3), like document chunks in the knowledge base.
public static partial class WebPageExtractor
{
    public const int MaxTextLength = 60_000;
    public const int MaxProducts = 5;
    public const int MaxSpecsPerProduct = 25;

    private static readonly string[] Noise =
    [
        "script", "style", "noscript", "template", "svg", "canvas", "iframe", "object", "embed", "nav", "header", "footer",
        "aside", "form", "button", "select", "dialog", "[hidden]", "[aria-hidden='true']", "[role='navigation']",
        "[role='banner']", "[role='contentinfo']", "[role='dialog']",
    ];

    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "section", "article", "main", "li", "ul", "ol", "h1", "h2", "h3", "h4", "h5", "h6", "br", "tr",
        "table", "dl", "dt", "dd", "blockquote", "pre", "figure", "figcaption", "summary", "details",
    };

    public static ExtractedPage Extract(string html, string url)
    {
        var document = new HtmlParser().ParseDocument(html);

        var title = Collapse(document.QuerySelector("meta[property='og:title']")?.GetAttribute("content")
                             ?? document.Title ?? "");
        var products = ReadProducts(document);

        foreach (var element in document.QuerySelectorAll(string.Join(',', Noise)).ToList())
            element.Remove();
        var root = document.QuerySelector("main, [role='main'], article") ?? document.Body;
        var text = root is null ? "" : ReadableText(root);

        return new ExtractedPage(url, title.Length > 200 ? title[..200] : title, products, text);
    }

    // ── Structured product data (JSON-LD) ───────────────────────────────────

    private static List<ProductFacts> ReadProducts(IDocument document)
    {
        var found = new List<ProductFacts>();
        foreach (var script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            try
            {
                using var json = JsonDocument.Parse(script.TextContent, new JsonDocumentOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                    MaxDepth = 32,
                });
                Visit(json.RootElement, found, depth: 0);
            }
            catch (JsonException)
            {
                // Broken JSON-LD is common; the text is still there.
            }
        }
        return [.. found.DistinctBy(p => (p.Name, p.Price)).Take(MaxProducts)];
    }

    private static void Visit(JsonElement element, List<ProductFacts> found, int depth)
    {
        if (depth > 6 || found.Count >= MaxProducts * 2)
            return;
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                Visit(item, found, depth + 1);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object)
            return;

        if (HasType(element, "Product") && ToFacts(element) is { } facts)
            found.Add(facts);
        // Containers: @graph (several items), ProductGroup.hasVariant (one Product per size/colour/storage).
        foreach (var name in new[] { "@graph", "hasVariant", "itemListElement", "item", "mainEntity" })
        {
            if (element.TryGetProperty(name, out var child))
                Visit(child, found, depth + 1);
        }
    }

    private static ProductFacts? ToFacts(JsonElement product)
    {
        var name = Text(product, "name");
        if (string.IsNullOrWhiteSpace(name))
            return null;   // e.g. a review block that only says "@type": "Product"

        string? brand = null;
        if (product.TryGetProperty("brand", out var b))
            brand = b.ValueKind switch
            {
                JsonValueKind.Object => Text(b, "name"),   // {"@type":"Brand","name":"Samsung"}
                JsonValueKind.String => b.GetString(),     // "Samsung"
                _ => null,
            };

        string? sku = null;
        if (product.TryGetProperty("sku", out var s))
            sku = s.ValueKind == JsonValueKind.Array ? s.EnumerateArray().Select(x => x.ToString()).FirstOrDefault() : s.ToString();

        var (price, availability) = ReadOffer(product);
        var specs = new List<string>();
        if (product.TryGetProperty("additionalProperty", out var properties) && properties.ValueKind == JsonValueKind.Array)
        {
            foreach (var property in properties.EnumerateArray())
            {
                var label = Text(property, "name");
                var value = Text(property, "value");
                if (!string.IsNullOrWhiteSpace(label) && !string.IsNullOrWhiteSpace(value))
                    specs.Add($"{Collapse(label)}: {Collapse(value)}{(Text(property, "unitText") is { } unit ? " " + unit : "")}");
                if (specs.Count >= MaxSpecsPerProduct)
                    break;
            }
        }
        foreach (var simple in new[] { "color", "material", "model", "gtin13", "mpn" })
        {
            if (Text(product, simple) is { Length: > 0 } value && specs.Count < MaxSpecsPerProduct)
                specs.Add($"{simple}: {Collapse(value)}");
        }

        return new ProductFacts(Collapse(name), brand is null ? null : Collapse(brand), sku, price, availability, specs);
    }

    private static (string? Price, string? Availability) ReadOffer(JsonElement product)
    {
        if (!product.TryGetProperty("offers", out var offers))
            return (null, null);
        var offer = offers.ValueKind == JsonValueKind.Array ? offers.EnumerateArray().FirstOrDefault() : offers;
        if (offer.ValueKind != JsonValueKind.Object)
            return (null, null);

        var currency = (Text(offer, "priceCurrency") ?? "").ToUpperInvariant();
        string? price = null;
        if (Number(offer, "price") is { } single)
            price = $"{single} {currency}".Trim();
        else if (Number(offer, "lowPrice") is { } low)
            price = Number(offer, "highPrice") is { } high && high != low ? $"{low}–{high} {currency}".Trim() : $"{low} {currency}".Trim();
        else if (offer.TryGetProperty("priceSpecification", out var spec) && spec.ValueKind == JsonValueKind.Object
                 && Number(spec, "price") is { } specified)
            price = $"{specified} {Text(spec, "priceCurrency") ?? currency}".Trim();

        var availability = Text(offer, "availability") is { } a ? Availability(a) : null;
        return (price, availability);
    }

    // "https://schema.org/InStock" → "in stock"
    private static string Availability(string value)
    {
        var name = value[(value.LastIndexOf('/') + 1)..];
        return name switch
        {
            "InStock" => "in stock",
            "OutOfStock" => "out of stock",
            "SoldOut" => "sold out",
            "PreOrder" or "PreSale" => "available for pre-order",
            "BackOrder" => "on back order",
            "LimitedAvailability" => "limited availability",
            "OnlineOnly" => "in stock (online only)",
            "InStoreOnly" => "in stores only",
            "Discontinued" => "discontinued",
            _ => name,
        };
    }

    private static bool HasType(JsonElement element, string type) =>
        element.TryGetProperty("@type", out var t) && (t.ValueKind == JsonValueKind.String
            ? t.GetString() == type
            : t.ValueKind == JsonValueKind.Array && t.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && x.GetString() == type));

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.Array => value.EnumerateArray().Select(v => v.ToString()).FirstOrDefault(),
            _ => null,
        } : null;

    // Prices as given, normalised to a plain decimal ("559.00", 559 → "559.00"; "454.471545" → "454.47").
    private static string? Number(JsonElement element, string property)
    {
        var raw = Text(element, property);
        if (raw is null || !decimal.TryParse(raw.Replace(",", "", StringComparison.Ordinal), NumberStyles.Number,
                CultureInfo.InvariantCulture, out var value) || value <= 0)
            return null;
        return Math.Round(value, 2).ToString("0.00", CultureInfo.InvariantCulture);
    }

    // ── Readable text ───────────────────────────────────────────────────────

    private static string ReadableText(IElement root)
    {
        var builder = new StringBuilder();
        Write(root, builder);
        var lines = builder.ToString().Split('\n')
            .Select(line => Collapse(TemplateExpression().Replace(line, " ")))
            .Where(line => line.Length > 1);
        // Drop repeated lines (menus and banners that survive in <div>s show up many times).
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new StringBuilder();
        foreach (var line in lines)
        {
            if (!seen.Add(line))
                continue;
            if (result.Length + line.Length + 1 > MaxTextLength)
                break;
            result.Append(line).Append('\n');
        }
        return result.ToString().TrimEnd();
    }

    private static void Write(INode node, StringBuilder text)
    {
        foreach (var child in node.ChildNodes)
        {
            if (child is IText t)
            {
                // Line breaks inside a text node are just spaces in HTML; only block elements start new lines.
                text.Append(Whitespace().Replace(t.Data, " "));
                continue;
            }
            if (child is not IElement element)
                continue;
            var tag = element.LocalName;
            if (tag == "tr")
            {
                // One line per table row: "Display | 6.6 inch Super AMOLED".
                var cells = element.Children.Where(c => c.LocalName is "td" or "th").Select(c => Collapse(c.TextContent)).Where(c => c.Length > 0);
                text.Append('\n').Append(string.Join(" | ", cells)).Append('\n');
                continue;
            }
            if (tag == "dt")
            {
                text.Append('\n').Append(Collapse(element.TextContent)).Append(": ");
                continue;
            }
            if (tag == "dd")
            {
                text.Append(Collapse(element.TextContent)).Append('\n');
                continue;
            }
            var block = Blocks.Contains(tag);
            if (block)
                text.Append('\n');
            Write(element, text);
            if (block)
                text.Append('\n');
            else
                text.Append(' ');
        }
    }

    // Unrendered client-side template code ("{{priceAnchor.totalPrice}}"): pages that fill in prices with JavaScript
    // after loading ship these placeholders in their HTML. They mean nothing to a reader.
    [System.Text.RegularExpressions.GeneratedRegex(@"\{\{.*?\}\}")]
    private static partial System.Text.RegularExpressions.Regex TemplateExpression();

    [System.Text.RegularExpressions.GeneratedRegex(@"\s+")]
    private static partial System.Text.RegularExpressions.Regex Whitespace();

    private static string Collapse(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
