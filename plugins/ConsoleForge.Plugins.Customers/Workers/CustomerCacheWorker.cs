using ConsoleForge.Contracts.Workers;

using Microsoft.Extensions.Logging;
using ConsoleForge.Plugins.Customers.Data;

namespace ConsoleForge.Plugins.Customers.Workers;

/// <summary>
/// Keeps a lightweight count of customers for diagnostics. A real production
/// worker would claim outbox rows or synchronize an external system; this one
/// shows the lifecycle, cancellation and repository usage without side effects.
/// </summary>
public sealed class CustomerCacheWorker : IBackgroundWorker
{
    private readonly ICustomerRepository _repository;

    public CustomerCacheWorker(ICustomerRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public string Name => "customer-cache";

    public string Description => "Refreshes a customer count for diagnostics.";

    public async Task RunAsync(IWorkerContext context, CancellationToken cancellationToken)
    {
        var seconds = int.TryParse(
            context.Configuration["ConsoleForge:Plugins:Customers:RefreshSeconds"],
            out var configured)
            ? Math.Clamp(configured, 5, 3600)
            : 60;

        context.Logger.LogInformation("Customer cache worker started (every {Seconds}s).", seconds);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
                var customers = await _repository
                    .ListAsync(search: null, limit: 500, cancellationToken)
                    .ConfigureAwait(false);

                context.ReportProgress($"{customers.Count} customer(s) cached");
                context.Logger.LogDebug("Customer count refreshed: {Count}.", customers.Count);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception exception)
            {
                // Let the supervisor apply its restart/backoff policy.
                context.Logger.LogWarning(exception, "Customer count refresh failed.");
                throw;
            }
        }
    }
}
