using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Orders.Api.Domain;

namespace Orders.Api.Features;

public sealed record CreateOrderRequest(
    Guid CustomerId,
    [property: Required, RegularExpression("^[A-Z]{3}$", ErrorMessage = "Currency must be a three-letter ISO 4217 code.")]
    [property: Description("ISO 4217 code, for example USD")]
    string Currency,
    [property: Required, MinLength(1), MaxLength(100)]
    IReadOnlyList<CreateOrderItem> Items);

public sealed record CreateOrderItem(
    [property: Required, StringLength(64)] string Sku,
    [property: Range(1, 1000)] int Quantity,
    [property: Range(typeof(decimal), "0.01", "1000000")] decimal UnitPrice);

public sealed record OrderResponse(
    Guid Id,
    Guid CustomerId,
    OrderStatus Status,
    string? PaymentFailureReason,
    string Currency,
    decimal TotalAmount,
    IReadOnlyList<OrderItemResponse> Items,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record OrderItemResponse(string Sku, int Quantity, decimal UnitPrice, decimal LineTotal);

public sealed record OrderSummary(
    Guid Id,
    Guid CustomerId,
    OrderStatus Status,
    string Currency,
    decimal TotalAmount,
    DateTimeOffset CreatedAt);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);
