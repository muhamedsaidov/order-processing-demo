namespace Orders.Api.Domain;

/// <summary>
/// Aggregate root. State changes only through its methods, so an order can never
/// reach a status that is not allowed from the current one.
/// </summary>
public sealed class Order
{
    private readonly List<OrderItem> _items = [];

    public Guid Id { get; private set; }
    public Guid CustomerId { get; private set; }
    public string Currency { get; private set; } = null!;
    public decimal TotalAmount { get; private set; }
    public OrderStatus Status { get; private set; }
    public string? PaymentFailureReason { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public IReadOnlyList<OrderItem> Items => _items;

    /// <summary>Optimistic concurrency token, mapped to the PostgreSQL xmin system column.</summary>
    public uint Version { get; private set; }

    private Order()
    {
    }

    public static Order Create(Guid customerId, string currency, IEnumerable<OrderItem> items, DateTimeOffset now)
    {
        if (customerId == Guid.Empty)
        {
            throw new InvalidOrderException("An order must belong to a customer.");
        }

        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
        {
            throw new InvalidOrderException("Currency must be a three-letter ISO 4217 code.");
        }

        var order = new Order
        {
            Id = Guid.CreateVersion7(now),
            CustomerId = customerId,
            Currency = currency,
            Status = OrderStatus.PendingPayment,
            CreatedAt = now,
            UpdatedAt = now
        };

        order._items.AddRange(items);

        if (order._items.Count == 0)
        {
            throw new InvalidOrderException("An order must contain at least one item.");
        }

        order.TotalAmount = order._items.Sum(item => item.LineTotal);

        return order;
    }

    public void MarkPaid(DateTimeOffset now) => ChangeStatus(OrderStatus.Paid, now);

    public void MarkPaymentFailed(string reason, DateTimeOffset now)
    {
        ChangeStatus(OrderStatus.PaymentFailed, now);
        PaymentFailureReason = reason;
    }

    public void Cancel(DateTimeOffset now) => ChangeStatus(OrderStatus.Cancelled, now);

    private void ChangeStatus(OrderStatus next, DateTimeOffset now)
    {
        // Paid, PaymentFailed and Cancelled are final.
        var allowed = Status == OrderStatus.PendingPayment
            && next is (OrderStatus.Paid or OrderStatus.PaymentFailed or OrderStatus.Cancelled);

        if (!allowed)
        {
            throw new InvalidOrderTransitionException(Status, next);
        }

        Status = next;
        UpdatedAt = now;
    }
}
