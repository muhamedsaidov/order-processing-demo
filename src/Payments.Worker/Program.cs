using Payments.Worker;

using var host = PaymentsWorker.CreateBuilder(args).Build();

await host.MigrateIfEnabledAsync();
await host.RunAsync();
