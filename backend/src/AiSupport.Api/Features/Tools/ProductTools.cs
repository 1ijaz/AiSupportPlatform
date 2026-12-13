using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;
using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Tools;

// TOOL: search the product catalog (read-only). The model decides WHEN to call it and with WHICH search words; this code
// decides WHAT it can see: the current business's products only (tenant filter), at most a few, and only customer-safe
// fields (availability instead of the exact stock count).
public sealed class ProductTools(AppDbContext db)
{
    public const int MaxResults = 5;
    private const int MaxWords = 8;

    // Shown to the model as the tool's documentation; the [Description] on the parameter becomes the JSON schema's.
    public const string Description =
        "Search the store's product catalog for current prices and availability. " +
        "Use it whenever the customer asks whether the store sells something, or about a product's price, sizes or stock.";

    public async Task<ProductSearchResult> SearchAsync(
        [Description("Product name or keywords, e.g. \"trail running shoe\" or \"Cloud Walker\".")] string query,
        CancellationToken cancellationToken = default)
    {
        var words = Words(query);
        if (words.Count == 0)
            return new ProductSearchResult([], "Ask the customer which product they mean.")
            {
                Outcome = ToolCallOutcome.InvalidArguments,
                Summary = "No search words",
            };

        // Candidates: any word in the name, SKU or description (ILIKE ANY: one SQL condition for the whole word list).
        var patterns = words.Select(w => $"%{EscapeLike(w)}%").ToArray();
        var candidates = await db.Products.AsNoTracking()
            .Where(p => patterns.Any(pattern => EF.Functions.ILike(p.Name, pattern, @"\"))
                        || patterns.Any(pattern => EF.Functions.ILike(p.Sku, pattern, @"\"))
                        || patterns.Any(pattern => EF.Functions.ILike(p.Description ?? "", pattern, @"\")))
            .Take(50)
            .ToListAsync(cancellationToken);

        // Rank: words in the NAME count double. Good enough for a catalog of hundreds; a big shop would use full-text or
        // vector search here, behind the same tool.
        var ranked = candidates
            .Select(p => (Product: p, Score: words.Sum(w =>
                (Contains(p.Name, w) ? 2 : 0) + (Contains(p.Sku, w) || Contains(p.Description, w) ? 1 : 0))))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Product.Name)
            .Take(MaxResults)
            .Select(x => ToInfo(x.Product))
            .ToList();

        var summary = $"{ranked.Count} product(s) for \"{string.Join(' ', words)}\"";
        return ranked.Count == 0
            ? new ProductSearchResult([], "No product matches. Tell the customer you couldn't find it; don't guess.") { Summary = summary }
            : new ProductSearchResult(ranked, "Answer the customer from these results.") { Summary = summary };
    }

    private static ProductInfo ToInfo(Product p) => new(
        p.Name,
        p.Sku,
        $"{p.Price.ToString("0.00", CultureInfo.InvariantCulture)} {p.Currency}",
        p.Availability switch
        {
            StockStatus.InStock => "in stock",
            StockStatus.LowStock => "low stock (only a few left)",
            _ => "out of stock",
        },
        p.Description);

    internal static List<string> Words(string? query) =>
        (query ?? "")
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(ch => char.IsLetterOrDigit(ch) || ch == '-').ToArray()).ToLowerInvariant())
            .Where(w => w.Length >= 2)
            .Distinct()
            .Take(MaxWords)
            .ToList();

    private static bool Contains(string? text, string word) =>
        text is not null && text.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static string EscapeLike(string text) =>
        text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}

// What the model gets back (serialized to JSON). Note = a hint for the model when there's nothing to show.
public sealed record ProductSearchResult(IReadOnlyList<ProductInfo> Products, string? Note) : IToolOutcome
{
    [JsonIgnore] public ToolCallOutcome Outcome { get; init; } = ToolCallOutcome.Succeeded;
    [JsonIgnore] public string Summary { get; init; } = "";
}

public sealed record ProductInfo(string Name, string Sku, string Price, string Availability, string? Description);
