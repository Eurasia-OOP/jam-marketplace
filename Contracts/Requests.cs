namespace SushiMarketplace.Api.Contracts;

public sealed record CreateOrderRequest(IReadOnlyList<CreateOrderItem> Items);
public sealed record CreateOrderItem(Guid ProductId, int Quantity);

public sealed record OrderResponse(
    Guid Id,
    string Status,
    DateTimeOffset CreatedAt,
    IReadOnlyList<OrderLineResponse> Items,
    decimal Total,
    IReadOnlyList<OrderEventResponse> Events);

public sealed record OrderLineResponse(
    Guid ProductId,
    string ProductName,
    decimal UnitPrice,
    int Quantity);

public sealed record OrderEventResponse(
    long Id,
    string Type,
    string From,
    string To,
    DateTimeOffset OccurredAt);

public sealed record OrderTransitionResponse(
    Guid OrderId,
    string Status,
    bool Replayed,
    long EventId);
