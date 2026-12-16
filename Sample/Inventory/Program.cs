var builder = WebApplication.CreateBuilder(args);
if (args.Contains("--worker"))
    builder.Services.AddHostedService<InventoryWorker>();
var app = builder.Build();
app.MapGet("/inventory", () => new[] { "Amber spool", "Blue reel" });
app.Run();

sealed class InventoryWorker(ILogger<InventoryWorker> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken token)
    {
        log.LogInformation("Inventory worker started");
        return Task.CompletedTask;
    }
}
