using System.Text.Json.Serialization;
using Messaging;
using Messaging.Contracts;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.EntityFrameworkCore;
using Orders.Api.Features;
using Orders.Api.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

services.AddDbContext<OrdersDbContext>(options => options
    .UseNpgsql(builder.Configuration.GetConnectionString("Orders"))
    .UseSnakeCaseNamingConvention());

services.AddMessaging<OrdersDbContext>();
services.AddKafkaConsumer<PaymentProcessed, PaymentProcessedHandler, OrdersDbContext>(Topics.PaymentProcessed);

services.AddScoped<CreateOrderHandler>();
services.AddScoped<CancelOrderHandler>();
services.AddScoped<GetOrderHandler>();
services.AddScoped<ListOrdersHandler>();

services.AddValidation();
services.AddProblemDetails();
services.AddExceptionHandler<ExceptionToProblemDetailsHandler>();
services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

services.AddOpenApi();
services.AddHttpLogging(options =>
{
    options.CombineLogs = true;
    options.LoggingFields = HttpLoggingFields.RequestMethod
        | HttpLoggingFields.RequestPath
        | HttpLoggingFields.ResponseStatusCode
        | HttpLoggingFields.Duration;
});

services.AddHealthChecks()
    .AddDbContextCheck<OrdersDbContext>("postgres", tags: ["ready"])
    .AddCheck<KafkaHealthCheck>("kafka", tags: ["ready"]);

var app = builder.Build();

app.UseHttpLogging();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.MapOpenApi();
app.MapScalarApiReference();
app.MapOrderEndpoints();

// Live: the process responds. Ready: it can also reach the services it depends on.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.MigrateAsync();
}

await app.RunAsync();
