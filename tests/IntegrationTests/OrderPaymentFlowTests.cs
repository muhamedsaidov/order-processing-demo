using System.Text;
using Messaging.Contracts;
using Messaging.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Orders.Api.Domain;
using Payments.Worker;

namespace IntegrationTests;

/// <summary>Both services together: from the HTTP request to the final order status.</summary>
public sealed class OrderPaymentFlowTests(OrderPaymentFlowTests.Fixture fixture)
    : IClassFixture<OrderPaymentFlowTests.Fixture>
{
    public sealed class Fixture : IAsyncLifetime
    {
        public TestInfrastructure Infrastructure { get; } = new();
        public TestPaymentGateway Gateway { get; } = new();
        public OrdersApiFactory Api { get; private set; } = null!;
        public IHost Worker { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            await Infrastructure.StartAsync();

            Api = new OrdersApiFactory(Infrastructure);
            Api.StartServer();

            var builder = PaymentsWorker.CreateBuilder([]);
            builder.Configuration.AddInMemoryCollection(Infrastructure.ServiceSettings("Payments"));
            builder.Configuration["Messaging:ConsumerGroup"] = "payments-worker";
            builder.Services.AddSingleton<IPaymentGateway>(Gateway);

            Worker = builder.Build();
            await Worker.MigrateIfEnabledAsync();
            await Worker.StartAsync();
        }

        public async ValueTask DisposeAsync()
        {
            await Worker.StopAsync();
            Worker.Dispose();
            await Api.DisposeAsync();
            await Infrastructure.DisposeAsync();
        }
    }

    [Fact]
    public async Task Order_becomes_paid()
    {
        var order = await fixture.Api.CreateOrderAsync();

        await fixture.Api.WaitForStatusAsync(order.Id, OrderStatus.Paid);
    }

    [Fact]
    public async Task Declined_payment_marks_the_order_with_the_reason()
    {
        var order = await fixture.Api.CreateOrderAsync(TestPaymentGateway.Declined);

        var failed = await fixture.Api.WaitForStatusAsync(order.Id, OrderStatus.PaymentFailed);

        Assert.Equal("Card declined", failed.PaymentFailureReason);
        Assert.Equal(1, fixture.Gateway.CallsFor(order.Id));
    }

    [Fact]
    public async Task Temporary_failure_is_retried()
    {
        var order = await fixture.Api.CreateOrderAsync(TestPaymentGateway.FailsTwice);

        await fixture.Api.WaitForStatusAsync(order.Id, OrderStatus.Paid);

        Assert.Equal(3, fixture.Gateway.CallsFor(order.Id));
    }

    [Fact]
    public async Task Message_that_always_fails_goes_to_the_dead_letter_topic()
    {
        var order = await fixture.Api.CreateOrderAsync(TestPaymentGateway.AlwaysFails);

        var reason = await WaitForDeadLetterAsync(order.Id);

        Assert.Equal("Provider is broken", reason);
        Assert.Equal(3, fixture.Gateway.CallsFor(order.Id));
        Assert.Equal(OrderStatus.PendingPayment, (await fixture.Api.GetOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task Database_outage_does_not_send_messages_to_the_dead_letter_topic()
    {
        var order = await fixture.Api.CreateOrderAsync(TestPaymentGateway.DatabaseOutage);

        await fixture.Api.WaitForStatusAsync(order.Id, OrderStatus.Paid);

        Assert.Equal(6, fixture.Gateway.CallsFor(order.Id));
    }

    [Fact]
    public async Task Malformed_message_does_not_block_the_partition()
    {
        var order = await fixture.Api.CreateOrderAsync();
        var paid = await fixture.Api.WaitForStatusAsync(order.Id, OrderStatus.Paid);
        var next = Guid.NewGuid();

        // Both messages have the same key, so the valid one waits behind the malformed one.
        await fixture.Api.PublishRawAsync(Topics.OrderCreated, paid.Id, """{"orderId":"oops"}""", Guid.NewGuid());
        await fixture.Api.PublishAsync(
            Topics.OrderCreated, paid.Id, new OrderCreated(next, 10m, "USD"), Guid.NewGuid());

        await WaitForDeadLetterAsync(paid.Id);
        await WaitForPaymentAsync(next);
    }

    [Fact]
    public async Task Repeated_message_charges_the_customer_once()
    {
        var orderId = Guid.NewGuid();
        var marker = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var message = new OrderCreated(orderId, 10m, "USD");

        await fixture.Api.PublishAsync(Topics.OrderCreated, orderId, message, messageId);
        await fixture.Api.PublishAsync(Topics.OrderCreated, orderId, message, messageId);
        // Same order, but another message id: stopped by the check in the handler, not by the inbox.
        await fixture.Api.PublishAsync(Topics.OrderCreated, orderId, message, Guid.NewGuid());
        await fixture.Api.PublishAsync(
            Topics.OrderCreated, orderId, message with { OrderId = marker }, Guid.NewGuid());
        await WaitForPaymentAsync(marker);

        Assert.Equal(1, fixture.Gateway.CallsFor(orderId));
    }

    private Task<string> WaitForDeadLetterAsync(Guid key) =>
        Eventually.GetAsync(
            () => Task.FromResult(fixture.Infrastructure
                .ReadTopic(Topics.DeadLetter(Topics.OrderCreated))
                .Where(message => message.Key == key.ToString())
                .Select(message => Encoding.UTF8.GetString(
                    message.Headers.GetLastBytes(MessageHeaders.DeadLetterReason)))
                .FirstOrDefault()),
            $"message with key {key} is dead-lettered");

    private async Task WaitForPaymentAsync(Guid orderId)
    {
        await using var scope = fixture.Worker.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();

        await Eventually.GetAsync(
            () => db.Payments.AsNoTracking().SingleOrDefaultAsync(payment => payment.OrderId == orderId),
            $"order {orderId} is charged");
    }
}
