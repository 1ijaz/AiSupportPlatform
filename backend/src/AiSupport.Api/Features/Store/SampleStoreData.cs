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

    // Dates relative to "now", so the statuses and delivery estimates always look current. Try:
    //   SS-10421 + alex.morgan@example.com (shipped), SS-10422 + priya.shah@example.com (processing).
    public static IReadOnlyList<Order> Orders(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        return
        [
            new Order("SS-10421", "alex.morgan@example.com", "Alex Morgan", [Item("SS-TR2", "Trail Runner 2", 1, 129.00m)], Currency, now.AddDays(-3))
                .Ship(now.AddDays(-1), "UPS", "1Z999AA10123456784", today.AddDays(2)),
            new Order("SS-10422", "priya.shah@example.com", "Priya Shah",
                    [Item("SS-CLD", "Cloud Walker", 1, 89.00m), Item("SS-SOK", "Performance Running Socks (3 pack)", 2, 18.00m)], Currency, now.AddHours(-5))
                .ExpectBy(today.AddDays(5)),
            new Order("SS-10423", "sam.lee@example.com", "Sam Lee", [Item("SS-HKB", "Summit Hiking Boot", 1, 179.00m)], Currency, now.AddDays(-12))
                .Ship(now.AddDays(-10), "FedEx", "784512369874", today.AddDays(-7))
                .Deliver(now.AddDays(-7)),
            new Order("SS-10424", "alex.morgan@example.com", "Alex Morgan", [Item("SS-KID", "Junior Sprinter", 1, 49.00m)], Currency, now.AddDays(-8))
                .Cancel(),
            new Order("SS-10425", "jordan.kim@example.com", "Jordan Kim",
                    [Item("SS-INS", "Comfort Insoles", 1, 25.00m), Item("SS-CLN", "Shoe Care Kit", 1, 22.00m)], Currency, now.AddDays(-2))
                .Ship(now.AddDays(-1), "USPS", "9400111899223334445566", today.AddDays(3)),
            new Order("SS-10426", "chris.diaz@example.com", "Chris Diaz", [Item("SS-RCE", "Race Flat Pro", 1, 159.00m)], Currency, now.AddDays(-1))
                .ExpectBy(today.AddDays(14)),
        ];
    }

    private static OrderItem Item(string sku, string name, int quantity, decimal price) => new(sku, name, quantity, price);
}
