using AiSupport.Api.Domain;

namespace AiSupport.Api.Features.Store;

// Fictional catalog matching the sample knowledge base (samples/knowledge-base: "Stride Shoes"), so the documents
// (policies) and the live data (prices, stock) tell one consistent story. Loaded on request from the Store data page.
public static class SampleStoreData
{
    public const string Currency = "USD";

    public static IReadOnlyList<Product> Products() =>
    [
        new("SS-TR2", "Trail Runner 2", "Trail running shoe with a grippy outsole and a waterproof upper. Men's and women's sizes 5-13.", 129.00m, Currency, 24),
        new("SS-CLD", "Cloud Walker", "Lightweight everyday walking shoe with extra cushioning. Sizes 5-12.", 89.00m, Currency, 3),
        new("SS-RCE", "Race Flat Pro", "Racing flat for road races from 5K to marathon. Sizes 6-12.", 159.00m, Currency, 0),
        new("SS-KID", "Junior Sprinter", "Kids' running shoe with hook-and-loop straps. Kids' sizes 10-3.", 49.00m, Currency, 41),
        new("SS-HKB", "Summit Hiking Boot", "Leather hiking boot, waterproof, ankle support. Sizes 6-13.", 179.00m, Currency, 12),
        new("SS-SOK", "Performance Running Socks (3 pack)", "Moisture-wicking running socks, cushioned heel. Sizes S, M, L.", 18.00m, Currency, 120),
        new("SS-INS", "Comfort Insoles", "Arch-support insoles; cut to size. Fit most Stride Shoes models.", 25.00m, Currency, 2),
        new("SS-CLN", "Shoe Care Kit", "Cleaner, brush and waterproofing spray for all shoe materials.", 22.00m, Currency, 35),
    ];
}
