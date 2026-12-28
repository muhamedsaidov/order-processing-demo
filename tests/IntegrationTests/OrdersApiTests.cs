using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Messaging.Contracts;
using Messaging.Inbox;
using Microsoft.EntityFrameworkCore;
using Orders.Api.Domain;
using Orders.Api.Features;

namespace IntegrationTests;

/// <summary>
/// Orders.Api alone. Payments.Worker does not run, so orders stay pending and
/// each test decides which payment result arrives.
/// </summary>
public sealed class OrdersApiTests(OrdersApiTests.Fixture fixture) : IClassFixture<OrdersApiTests.Fixture>
{
    public sealed class Fixture : IAsyncLifetime
    {
        private readonly TestInfrastructure _infrastructure = new();

        public TestInfrastructure Infrastructure => _infrastructure;
        public OrdersApiFactory Api { get; private set; } = null!;

        public async ValueTask InitializeAsync()
        {
            await _infrastructure.StartAsync();
            Api = new OrdersApiFactory(_infrastructure);
            Api.StartServer();
        }

        public async ValueTask DisposeAsync()
        {
            await Api.DisposeAsync();
            await _infrastructure.DisposeAsync();
        }
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly OrdersApiFactory _api = fixture.Api;
    private readonly HttpClient _client = fixture.Api.CreateClient();

    [Fact]
    public async Task Created_order_is_returned_and_can_be_read()
    {
        var response = await _client.PostAsJsonAsync("/api/orders", OrdersApiFactory.ValidOrder(25.50m), Token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<OrderResponse>(OrdersApiFactory.Json, Token);
        Assert.Equal($"/api/orders/{created!.Id}", response.Headers.Location?.ToString());

        var order = await _api.GetOrderAsync(created.Id);
        Assert.Equal(OrderStatus.PendingPayment, order.Status);
        Assert.Equal(25.50m, order.TotalAmount);
        Assert.Equal("KEYBOARD", Assert.Single(order.Items).Sku);
    }

    [Fact]
    public async Task Created_order_is_published_to_Kafka_through_the_outbox()
    {
        var order = await _api.CreateOrderAsync();

        await _api.QueryAsync(db => Eventually.GetAsync(
            () => db.OutboxMessages.AsNoTracking()
                .SingleOrDefaultAsync(m => m.Key == order.Id.ToString() && m.PublishedAt != null),
            "outbox message is published"));

        var message = Assert.Single(
            fixture.Infrastructure.ReadTopic(Topics.OrderCreated), m => m.Key == order.Id.ToString());
        Assert.Contains(order.Id.ToString(), message.Value);
    }

    [Theory]
    [InlineData("""{"customerId":"0198c5d2-0000-7000-8000-000000000001","currency":"USD","items":[]}""", "Items")]
    [InlineData("""{"customerId":"0198c5d2-0000-7000-8000-000000000001","currency":"usd","items":[{"sku":"A","quantity":1,"unitPrice":1}]}""", "Currency")]
    [InlineData("""{"customerId":"0198c5d2-0000-7000-8000-000000000001","currency":"USD","items":[{"sku":"A","quantity":0,"unitPrice":1}]}""", "Items[0].Quantity")]
    public async Task Invalid_request_returns_validation_problem(string body, string invalidField)
    {
        var response = await PostJsonAsync(body);

        var problem = await ReadProblemAsync(response, HttpStatusCode.BadRequest);
        var fields = problem.GetProperty("errors").EnumerateObject().Select(error => error.Name);
        Assert.Contains(invalidField, fields, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("""{"customerId":""")]
    [InlineData("""{"customerId":"0198c5d2-0000-7000-8000-000000000001","currency":"USD","items":[{"sku":"A","quantity":1,"unitPrice":9.999}]}""")]
    [InlineData("""{"customerId":"00000000-0000-0000-0000-000000000000","currency":"USD","items":[{"sku":"A","quantity":1,"unitPrice":1}]}""")]
    public async Task Malformed_json_and_broken_domain_rules_return_problem_details(string body) =>
        await ReadProblemAsync(await PostJsonAsync(body), HttpStatusCode.BadRequest);

    [Fact]
    public async Task Unknown_order_returns_404_problem()
    {
        var id = Guid.NewGuid();

        await ReadProblemAsync(await _client.GetAsync($"/api/orders/{id}", Token), HttpStatusCode.NotFound);
        await ReadProblemAsync(
            await _client.PostAsync($"/api/orders/{id}/cancel", null, Token), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Order_can_be_cancelled_only_once()
    {
        var order = await _api.CreateOrderAsync();

        var first = await _client.PostAsync($"/api/orders/{order.Id}/cancel", null, Token);
        var second = await _client.PostAsync($"/api/orders/{order.Id}/cancel", null, Token);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        await ReadProblemAsync(second, HttpStatusCode.Conflict);
        Assert.Equal(OrderStatus.Cancelled, (await _api.GetOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task List_is_split_into_pages_from_newest_to_oldest()
    {
        var first = await _api.CreateOrderAsync();
        var second = await _api.CreateOrderAsync();
        var third = await _api.CreateOrderAsync();

        var page1 = await ListAsync("page=1&pageSize=2");
        var page2 = await ListAsync("page=2&pageSize=2");

        Assert.Equal([third.Id, second.Id], page1.Items.Select(order => order.Id));
        Assert.Equal(first.Id, page2.Items[0].Id);
        Assert.True(page1.TotalCount >= 3);
    }

    [Fact]
    public async Task List_can_be_filtered_by_status()
    {
        var cancelled = await _api.CreateOrderAsync();
        var pending = await _api.CreateOrderAsync();
        await _client.PostAsync($"/api/orders/{cancelled.Id}/cancel", null, Token);

        var page = await ListAsync("status=Cancelled&pageSize=100");

        Assert.Contains(page.Items, order => order.Id == cancelled.Id);
        Assert.DoesNotContain(page.Items, order => order.Id == pending.Id);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=101")]
    [InlineData("status=Unknown")]
    public async Task Invalid_list_parameters_return_problem(string query) =>
        await ReadProblemAsync(await _client.GetAsync($"/api/orders?{query}", Token), HttpStatusCode.BadRequest);

    [Fact]
    public async Task Repeated_payment_message_is_applied_once()
    {
        var order = await _api.CreateOrderAsync();
        var messageId = Guid.NewGuid();
        var payment = new PaymentProcessed(order.Id, Guid.NewGuid(), Succeeded: true, FailureReason: null);

        await _api.PublishAsync(Topics.PaymentProcessed, order.Id, payment, messageId);
        var paid = await _api.WaitForStatusAsync(order.Id, OrderStatus.Paid);

        // The marker has the same key, so it is in the same partition and is handled after the duplicate.
        var markerId = Guid.NewGuid();
        var marker = await _api.CreateOrderAsync();
        await _api.PublishAsync(Topics.PaymentProcessed, order.Id, payment, messageId);
        await _api.PublishAsync(
            Topics.PaymentProcessed, order.Id, payment with { OrderId = marker.Id }, markerId);
        await WaitUntilHandledAsync(markerId);

        Assert.Equal(paid.UpdatedAt, (await _api.GetOrderAsync(order.Id)).UpdatedAt);
        Assert.DoesNotContain(
            fixture.Infrastructure.ReadTopic(Topics.DeadLetter(Topics.PaymentProcessed)),
            message => message.Key == order.Id.ToString());
    }

    [Fact]
    public async Task Late_payment_does_not_reopen_a_cancelled_order()
    {
        var order = await _api.CreateOrderAsync();
        await _client.PostAsync($"/api/orders/{order.Id}/cancel", null, Token);

        var messageId = Guid.NewGuid();
        await _api.PublishAsync(
            Topics.PaymentProcessed,
            order.Id,
            new PaymentProcessed(order.Id, Guid.NewGuid(), Succeeded: true, FailureReason: null),
            messageId);
        await WaitUntilHandledAsync(messageId);

        Assert.Equal(OrderStatus.Cancelled, (await _api.GetOrderAsync(order.Id)).Status);
    }

    [Fact]
    public async Task Simultaneous_changes_of_one_order_are_detected()
    {
        var id = (await _api.CreateOrderAsync()).Id;

        await _api.QueryAsync(db1 => _api.QueryAsync(async db2 =>
        {
            var copy1 = await db1.Orders.SingleAsync(order => order.Id == id, Token);
            var copy2 = await db2.Orders.SingleAsync(order => order.Id == id, Token);

            copy1.Cancel(DateTimeOffset.UtcNow);
            await db1.SaveChangesAsync(Token);

            copy2.MarkPaid(DateTimeOffset.UtcNow);
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync(Token));
        }));
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    [InlineData("/openapi/v1.json")]
    public async Task Service_endpoints_respond(string path) =>
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(path, Token)).StatusCode);

    private Task<HttpResponseMessage> PostJsonAsync(string body) =>
        _client.PostAsync("/api/orders", new StringContent(body, Encoding.UTF8, "application/json"), Token);

    private async Task<PagedResponse<OrderSummary>> ListAsync(string query) =>
        (await _client.GetFromJsonAsync<PagedResponse<OrderSummary>>(
            $"/api/orders?{query}", OrdersApiFactory.Json, Token))!;

    private Task WaitUntilHandledAsync(Guid messageId) =>
        _api.QueryAsync(db => Eventually.GetAsync(
            () => db.Set<InboxMessage>().AsNoTracking().SingleOrDefaultAsync(message => message.Id == messageId),
            $"message {messageId} is handled"));

    private static async Task<JsonElement> ReadProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal((int)expected, problem.GetProperty("status").GetInt32());
        return problem;
    }
}
