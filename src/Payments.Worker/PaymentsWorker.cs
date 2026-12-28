using Messaging;
using Messaging.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Payments.Worker;

/// <summary>Builds the host. Kept outside Program.cs so that integration tests run the same setup.</summary>
public static class PaymentsWorker
{
    public static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        var services = builder.Services;

        services.AddDbContext<PaymentsDbContext>((provider, options) => options
            .UseNpgsql(provider.GetRequiredService<IConfiguration>().GetConnectionString("Payments"))
            .UseSnakeCaseNamingConvention());

        services.AddOptions<PaymentOptions>().BindConfiguration(PaymentOptions.SectionName);
        services.AddSingleton<IPaymentGateway, SimulatedPaymentGateway>();

        services.AddMessaging<PaymentsDbContext>();
        services.AddKafkaConsumer<OrderCreated, OrderCreatedHandler, PaymentsDbContext>(Topics.OrderCreated);

        return builder;
    }

    public static async Task MigrateIfEnabledAsync(this IHost host)
    {
        if (host.Services.GetRequiredService<IConfiguration>().GetValue<bool>("Database:MigrateOnStartup"))
        {
            await using var scope = host.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Database.MigrateAsync();
        }
    }
}
