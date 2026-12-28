using Confluent.Kafka;
using Messaging.Kafka;
using Messaging.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Messaging;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers the Kafka producer and the outbox publisher of a service.</summary>
    public static IServiceCollection AddMessaging<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext
    {
        services.AddOptions<MessagingOptions>()
            .BindConfiguration(MessagingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<MessagingOptions>>().Value;

            return new ProducerBuilder<string, string>(new ProducerConfig
            {
                BootstrapServers = options.BootstrapServers,
                Acks = Acks.All,
                EnableIdempotence = true,
                MessageTimeoutMs = 10_000
            }).Build();
        });

        services.AddHostedService<OutboxPublisher<TDbContext>>();
        return services;
    }

    /// <summary>Subscribes a handler to a topic.</summary>
    public static IServiceCollection AddKafkaConsumer<TMessage, THandler, TDbContext>(
        this IServiceCollection services,
        string topic)
        where THandler : class, IMessageHandler<TMessage>
        where TDbContext : DbContext
    {
        services.AddScoped<IMessageHandler<TMessage>, THandler>();
        services.AddHostedService(provider =>
            ActivatorUtilities.CreateInstance<KafkaConsumer<TMessage, TDbContext>>(provider, topic));

        return services;
    }
}
