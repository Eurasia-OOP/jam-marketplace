using Microsoft.EntityFrameworkCore;
using SushiMarketplace.Api.Contracts;
using SushiMarketplace.Api.Data;
using SushiMarketplace.Api.Domain;

namespace SushiMarketplace.Api.Services;

public sealed record OrderError(int StatusCode, string Title, string Detail);

public sealed record OrderResult<T>(T? Value, OrderError? Error)
{
    public bool IsSuccess => Error is null;

    public static OrderResult<T> Ok(T value) => new(value, null);
    public static OrderResult<T> Fail(int statusCode, string title, string detail) =>
        new(default, new OrderError(statusCode, title, detail));
}

public sealed class OrderLifecycle(MarketplaceDbContext db)
{
    public const string ReceivedEventType = "Received";
    public const int MaxIdempotencyKeyLength = 200;

    public static readonly IReadOnlyList<string> Actions = ["pay", "pack", "ship"];

    private static readonly IReadOnlyDictionary<OrderStatus, OrderStatus> Transitions =
        new Dictionary<OrderStatus, OrderStatus>
        {
            [OrderStatus.Received] = OrderStatus.Paid,
            [OrderStatus.Paid] = OrderStatus.Packed,
            [OrderStatus.Packed] = OrderStatus.Shipped
        };

    public async Task<OrderResult<OrderResponse>> CreateAsync(CreateOrderRequest request, CancellationToken ct)
    {
        if (request.Items is null || request.Items.Count == 0 || request.Items.Any(x => x.Quantity <= 0))
            return OrderResult<OrderResponse>.Fail(400, "Invalid order",
                "An order needs at least one item and every quantity must be positive.");

        List<(Guid ProductId, int Quantity)> requested;
        try
        {
            requested = request.Items
                .GroupBy(x => x.ProductId)
                .Select(g => (ProductId: g.Key, Quantity: checked(g.Sum(x => x.Quantity))))
                .ToList();
        }
        catch (OverflowException)
        {
            return OrderResult<OrderResponse>.Fail(400, "Invalid order",
                "Total quantity for a product exceeds the maximum allowed value.");
        }

        var productIds = requested.Select(x => x.ProductId).ToList();
        var products = await db.Products
            .Where(p => productIds.Contains(p.Id) && p.IsAvailable)
            .ToDictionaryAsync(p => p.Id, ct);

        if (products.Count != requested.Count)
            return OrderResult<OrderResponse>.Fail(400, "Invalid products",
                "One or more products do not exist or are unavailable.");

        var order = new Order();
        foreach (var (productId, quantity) in requested)
        {
            var product = products[productId];
            order.Items.Add(new OrderLine
            {
                OrderId = order.Id,
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = product.Price,
                Quantity = quantity
            });
        }

        order.Events.Add(new OrderEvent
        {
            OrderId = order.Id,
            Type = ReceivedEventType,
            FromStatus = OrderStatus.Received,
            ToStatus = OrderStatus.Received
        });

        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        return OrderResult<OrderResponse>.Ok(ToOrderResponse(order));
    }

    public async Task<OrderResult<OrderResponse>> GetByIdAsync(Guid id, CancellationToken ct)
    {
        var order = await db.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .Include(o => o.Events)
            .SingleOrDefaultAsync(o => o.Id == id, ct);

        return order is null
            ? OrderResult<OrderResponse>.Fail(404, "Order not found", $"Order {id} was not found.")
            : OrderResult<OrderResponse>.Ok(ToOrderResponse(order));
    }

    public async Task<OrderResult<OrderTransitionResponse>> TransitionAsync(
        Guid id,
        string action,
        string? rawIdempotencyKey,
        CancellationToken ct)
    {
        var normalizedAction = action.ToLowerInvariant();
        var key = rawIdempotencyKey?.Trim();
        if (key is { Length: > MaxIdempotencyKeyLength })
            return OrderResult<OrderTransitionResponse>.Fail(400, "Invalid idempotency key",
                $"Idempotency-Key must be at most {MaxIdempotencyKeyLength} characters.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var order = await db.Orders
            .FromSqlInterpolated($"SELECT * FROM \"Orders\" WHERE \"Id\" = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

        if (order is null)
            return OrderResult<OrderTransitionResponse>.Fail(404, "Order not found", $"Order {id} was not found.");

        if (!string.IsNullOrEmpty(key))
        {
            var prior = await db.OrderEvents
                .AsNoTracking()
                .SingleOrDefaultAsync(e => e.OrderId == id && e.IdempotencyKey == key, ct);

            if (prior is not null)
            {
                if (prior.Type != normalizedAction)
                    return OrderResult<OrderTransitionResponse>.Fail(409, "Idempotency key conflict",
                        "This key was already used for a different order transition.");

                await transaction.CommitAsync(ct);
                return OrderResult<OrderTransitionResponse>.Ok(
                    new OrderTransitionResponse(id, prior.ToStatus.ToString(), true, prior.Id));
            }
        }

        if (!TryGetNextStatus(order.Status, normalizedAction, out var next))
            return OrderResult<OrderTransitionResponse>.Fail(409, "Invalid order transition",
                $"Cannot {normalizedAction} an order in state {order.Status}. Allowed next state is defined by the order state machine.");

        var previous = order.Status;
        order.Status = next;
        var orderEvent = new OrderEvent
        {
            OrderId = order.Id,
            Type = normalizedAction,
            FromStatus = previous,
            ToStatus = next,
            IdempotencyKey = string.IsNullOrEmpty(key) ? null : key
        };

        db.OrderEvents.Add(orderEvent);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return OrderResult<OrderTransitionResponse>.Ok(
            new OrderTransitionResponse(id, next.ToString(), false, orderEvent.Id));
    }

    private static bool TryGetNextStatus(OrderStatus current, string normalizedAction, out OrderStatus next)
    {
        var expected = normalizedAction switch
        {
            "pay" => OrderStatus.Paid,
            "pack" => OrderStatus.Packed,
            "ship" => OrderStatus.Shipped,
            _ => (OrderStatus?)null
        };

        if (expected is not null && Transitions.TryGetValue(current, out next) && next == expected)
            return true;

        next = default;
        return false;
    }

    private static OrderResponse ToOrderResponse(Order order) => new(
        order.Id,
        order.Status.ToString(),
        order.CreatedAt,
        order.Items.Select(i => new OrderLineResponse(i.ProductId, i.ProductName, i.UnitPrice, i.Quantity)).ToList(),
        order.Items.Sum(i => i.UnitPrice * i.Quantity),
        order.Events
            .OrderBy(e => e.Id)
            .Select(e => new OrderEventResponse(e.Id, e.Type, e.FromStatus.ToString(), e.ToStatus.ToString(), e.OccurredAt))
            .ToList());
}
