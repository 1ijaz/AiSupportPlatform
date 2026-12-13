using AiSupport.Api.Common.Tenancy;

namespace AiSupport.Api.Domain;

// A product in the business's catalog (Phase 9): LIVE data that changes too often for the knowledge base (price, stock).
// The assistant reads it through a TOOL at the moment a customer asks, instead of from a document that may be stale.
// Loaded from sample data for now; a real shop would sync it from its e-commerce system.
public sealed class Product : ITenantOwned
{
    public const int NameMaxLength = 200;
    public const int SkuMaxLength = 50;
    public const int DescriptionMaxLength = 1000;
    public const int LowStockThreshold = 5;

    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid BusinessId { get; private set; }   // stamped by AppDbContext

    public string Sku { get; private set; }
    public string Name { get; private set; }
    public string? Description { get; private set; }
    public decimal Price { get; private set; }
    public string Currency { get; private set; }   // ISO 4217, e.g. "USD"
    public int StockQuantity { get; private set; }

    public Product(string sku, string name, string? description, decimal price, string currency, int stockQuantity)
    {
        var validSku = DomainText.Required(sku, "Sku", "SKU", SkuMaxLength);
        var validName = DomainText.Required(name, "Name", "Name", NameMaxLength);
        var validDescription = DomainText.Optional(description, "Description", "Description", DescriptionMaxLength);
        if (price < 0)
            throw new DomainValidationException("Price", "Price can't be negative.");
        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
            throw new DomainValidationException("Currency", "Currency must be a 3-letter code such as USD.");
        if (stockQuantity < 0)
            throw new DomainValidationException("StockQuantity", "Stock can't be negative.");

        Sku = validSku;
        Name = validName;
        Description = validDescription;
        Price = decimal.Round(price, 2);
        Currency = currency;
        StockQuantity = stockQuantity;
    }

    private Product()
    {
        Sku = Name = Currency = "";
    }

    // What a customer may know: availability, not the exact count (that's business information).
    public StockStatus Availability => StockQuantity switch
    {
        0 => StockStatus.OutOfStock,
        <= LowStockThreshold => StockStatus.LowStock,
        _ => StockStatus.InStock,
    };
}

public enum StockStatus { InStock, LowStock, OutOfStock }
