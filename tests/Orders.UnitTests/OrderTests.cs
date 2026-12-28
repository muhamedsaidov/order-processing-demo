using Orders.Api.Domain;

namespace Orders.UnitTests;

public class OrderTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Now.AddMinutes(5);

    [Fact]
    public void New_order_waits_for_payment_and_has_calculated_total()
    {
        var order = Order.Create(
            Guid.NewGuid(),
            "USD",
            [new OrderItem("KEYBOARD", 2, 49.90m), new OrderItem("MOUSE", 1, 20.00m)],
            Now);

        Assert.Equal(OrderStatus.PendingPayment, order.Status);
        Assert.Equal(119.80m, order.TotalAmount);
        Assert.Equal(Now, order.CreatedAt);
        Assert.NotEqual(Guid.Empty, order.Id);
    }

    [Fact]
    public void Order_without_items_is_rejected() =>
        Assert.Throws<InvalidOrderException>(() => Order.Create(Guid.NewGuid(), "USD", [], Now));

    [Fact]
    public void Order_without_customer_is_rejected() =>
        Assert.Throws<InvalidOrderException>(
            () => Order.Create(Guid.Empty, "USD", [new OrderItem("MOUSE", 1, 1m)], Now));

    [Theory]
    [InlineData("")]
    [InlineData("US")]
    [InlineData("usd")]
    [InlineData("US1")]
    public void Order_with_invalid_currency_is_rejected(string currency) =>
        Assert.Throws<InvalidOrderException>(
            () => Order.Create(Guid.NewGuid(), currency, [new OrderItem("MOUSE", 1, 1m)], Now));

    [Theory]
    [InlineData("", 1, "10")]
    [InlineData("MOUSE", 0, "10")]
    [InlineData("MOUSE", -1, "10")]
    [InlineData("MOUSE", 1, "0")]
    [InlineData("MOUSE", 1, "-5")]
    [InlineData("MOUSE", 1, "9.999")]
    public void Invalid_item_is_rejected(string sku, int quantity, string unitPrice) =>
        Assert.Throws<InvalidOrderException>(() => new OrderItem(sku, quantity, decimal.Parse(unitPrice)));

    [Fact]
    public void Pending_order_can_be_paid()
    {
        var order = PendingOrder();

        order.MarkPaid(Later);

        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(Later, order.UpdatedAt);
    }

    [Fact]
    public void Failed_payment_keeps_the_reason()
    {
        var order = PendingOrder();

        order.MarkPaymentFailed("Card declined", Later);

        Assert.Equal(OrderStatus.PaymentFailed, order.Status);
        Assert.Equal("Card declined", order.PaymentFailureReason);
    }

    [Fact]
    public void Pending_order_can_be_cancelled()
    {
        var order = PendingOrder();

        order.Cancel(Later);

        Assert.Equal(OrderStatus.Cancelled, order.Status);
    }

    public static TheoryData<OrderStatus, OrderStatus> ForbiddenTransitions()
    {
        OrderStatus[] final = [OrderStatus.Paid, OrderStatus.PaymentFailed, OrderStatus.Cancelled];
        var data = new TheoryData<OrderStatus, OrderStatus>();

        foreach (var from in final)
        {
            foreach (var to in final)
            {
                data.Add(from, to);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ForbiddenTransitions))]
    public void Final_status_cannot_be_changed(OrderStatus from, OrderStatus to)
    {
        var order = PendingOrder();
        MoveTo(order, from, Now);

        Assert.Throws<InvalidOrderTransitionException>(() => MoveTo(order, to, Later));

        Assert.Equal(from, order.Status);
        Assert.Equal(Now, order.UpdatedAt);
    }

    private static Order PendingOrder() =>
        Order.Create(Guid.NewGuid(), "USD", [new OrderItem("MOUSE", 1, 20m)], Now);

    private static void MoveTo(Order order, OrderStatus status, DateTimeOffset now)
    {
        switch (status)
        {
            case OrderStatus.Paid:
                order.MarkPaid(now);
                break;
            case OrderStatus.PaymentFailed:
                order.MarkPaymentFailed("Declined", now);
                break;
            case OrderStatus.Cancelled:
                order.Cancel(now);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status));
        }
    }
}
