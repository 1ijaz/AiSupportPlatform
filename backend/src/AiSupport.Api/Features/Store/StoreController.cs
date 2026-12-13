using AiSupport.Api.Data;
using AiSupport.Api.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AiSupport.Api.Features.Store;

// The business's LIVE store data (Phase 9): what the assistant's tools read. Read-only here, plus sample data to try the
// tools with. (A real platform would sync it from the shop system; building a product editor isn't the point.)
// Tenant-filtered like everything else: a business only ever sees and replaces its own data.
[ApiController]
[Route("api/store")]
public sealed class StoreController(AppDbContext db) : ControllerBase
{
    // GET /api/store/products
    [HttpGet("products")]
    public async Task<IReadOnlyList<ProductResponse>> Products(CancellationToken cancellationToken) =>
        await db.Products
            .OrderBy(p => p.Name)
            .Select(p => new ProductResponse(p.Id, p.Sku, p.Name, p.Description, p.Price, p.Currency, p.StockQuantity))
            .ToListAsync(cancellationToken);

    // GET /api/store/orders (newest first). The business's own data, so all fields.
    [HttpGet("orders")]
    public async Task<IReadOnlyList<OrderResponse>> Orders(CancellationToken cancellationToken) =>
        await db.Orders
            .OrderByDescending(o => o.PlacedAtUtc)
            .Select(o => new OrderResponse(o.Id, o.OrderNumber, o.CustomerName, o.CustomerEmail, o.Status, o.Items,
                o.Total, o.Currency, o.PlacedAtUtc, o.EstimatedDelivery, o.Carrier, o.TrackingNumber))
            .ToListAsync(cancellationToken);

    // POST /api/store/sample-data → 204. Refused (409) when the business already has store data, so it never mixes with
    // or duplicates real data.
    [HttpPost("sample-data")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> LoadSampleData(CancellationToken cancellationToken)
    {
        if (await db.Products.AnyAsync(cancellationToken) || await db.Orders.AnyAsync(cancellationToken))
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Store data exists",
                detail: "This business already has store data. Remove it first to load the sample data.");

        db.Products.AddRange(SampleStoreData.Products());
        db.Orders.AddRange(SampleStoreData.Orders(DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    // DELETE /api/store/data → 204: removes all products and orders.
    [HttpDelete("data")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteData(CancellationToken cancellationToken)
    {
        await db.Products.ExecuteDeleteAsync(cancellationToken);
        await db.Orders.ExecuteDeleteAsync(cancellationToken);
        return NoContent();
    }
}

public sealed record OrderResponse(
    Guid Id, string OrderNumber, string CustomerName, string CustomerEmail, OrderStatus Status, IReadOnlyList<OrderItem> Items,
    decimal Total, string Currency, DateTimeOffset PlacedAtUtc, DateOnly? EstimatedDelivery, string? Carrier,
    string? TrackingNumber);

public sealed record ProductResponse(
    Guid Id, string Sku, string Name, string? Description, decimal Price, string Currency, int StockQuantity);
