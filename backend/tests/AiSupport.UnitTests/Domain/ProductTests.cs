using AiSupport.Api.Domain;

namespace AiSupport.UnitTests.Domain;

public sealed class ProductTests
{
    [Fact]
    public void New_product_is_trimmed_and_its_price_rounded_to_cents()
    {
        var product = new Product(" SS-1 ", " Trail Runner ", "  ", 129.999m, "USD", 10);

        Assert.Equal(("SS-1", "Trail Runner", (string?)null, 130.00m), (product.Sku, product.Name, product.Description, product.Price));
    }

    [Theory]
    [InlineData(-1, "USD", 1, "Price")]
    [InlineData(1, "usd", 1, "Currency")]
    [InlineData(1, "US", 1, "Currency")]
    [InlineData(1, "USD", -1, "StockQuantity")]
    public void Invalid_values_are_rejected(decimal price, string currency, int stock, string field)
    {
        var error = Assert.Throws<DomainValidationException>(() => new Product("SS-1", "Shoe", null, price, currency, stock));

        Assert.Equal(field, error.Field);
    }

    [Theory]
    [InlineData(0, StockStatus.OutOfStock)]
    [InlineData(1, StockStatus.LowStock)]
    [InlineData(Product.LowStockThreshold, StockStatus.LowStock)]
    [InlineData(Product.LowStockThreshold + 1, StockStatus.InStock)]
    public void Availability_hides_the_exact_count(int stock, StockStatus expected)
    {
        Assert.Equal(expected, new Product("SS-1", "Shoe", null, 1m, "USD", stock).Availability);
    }
}
