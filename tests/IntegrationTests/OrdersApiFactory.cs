using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Confluent.Kafka;
using Messaging;
using Messaging.Contracts;
using Messaging.Kafka;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Orders.Api.Domain;
using Orders.Api.Features;
using Orders.Api.Infrastructure;

namespace IntegrationTests;

/// <summary>Runs Orders.Api in memory against the real PostgreSQL and Kafka.</summary>
public sealed class OrdersApiFactory(TestInfrastructure infrastructure) : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        foreach (var (key, value) in infrastructure.ServiceSettings("Orders"))
        {
            builder.UseSetting(key, value);
        }
    }

    public static object ValidOrder(decimal unitPrice = 49.90m) => new
    {
        customerId = Guid.NewGuid(),
        currency = "USD",
        items = new[] { new { sku = "KEYBOARD", quantity = 1, unitPrice } }
    };

    public async Task<OrderResponse> CreateOrderAsync(decimal unitPrice = 49.90m)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync("/api/orders", ValidOrder(unitPrice));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OrderResponse>(Json))!;
    }

    public async Task<OrderResponse> GetOrderAsync(Guid id)
    {
        using var client = CreateClient();
        return (await client.GetFromJsonAsync<OrderResponse>($"/api/orders/{id}", Json))!;
    }

    public Task<OrderResponse> WaitForStatusAsync(Guid id, OrderStatus status) =>
        Eventually.GetAsync(
            async () => await GetOrderAsync(id) is { } order && order.Status == status ? order : null,
            $"order {id} becomes {status}");

    public async Task QueryAsync(Func<OrdersDbContext, Task> action)
    {
        await using var scope = Services.CreateAsyncScope();
        await action(scope.ServiceProvider.GetRequiredService<OrdersDbContext>());
    }

    /// <summary>Sends a message to Kafka directly, bypassing the outbox.</summary>
    public Task PublishAsync<T>(string topic, Guid orderId, T message, Guid messageId) =>
        PublishRawAsync(topic, orderId, MessageSerializer.Serialize(message), messageId);

    public Task PublishRawAsync(string topic, Guid orderId, string body, Guid messageId) =>
        Services.GetRequiredService<IProducer<string, string>>().ProduceAsync(topic, new Message<string, string>
        {
            Key = orderId.ToString(),
            Value = body,
            Headers = new Headers { { MessageHeaders.MessageId, Encoding.UTF8.GetBytes(messageId.ToString()) } }
        });
}
