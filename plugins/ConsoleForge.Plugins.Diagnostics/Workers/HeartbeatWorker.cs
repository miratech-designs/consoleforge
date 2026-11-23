using ConsoleForge.Contracts.Workers;

using Microsoft.Extensions.Logging;

namespace ConsoleForge.Plugins.Diagnostics.Workers;

/// <summary>
/// Example background worker. It is intentionally boring: a heartbeat proves
/// start/stop/restart, cancellation and progress reporting all work, without
/// depending on a database.
/// </summary>
public sealed class HeartbeatWorker : IBackgroundWorker
{
    public string Name => "heartbeat";

    public string Description => "Writes a heartbeat every few seconds; used to exercise worker lifecycle.";

    public async Task RunAsync(IWorkerContext context, CancellationToken cancellationToken)
    {
        var intervalSeconds = ReadInt(
            context.Configuration["ConsoleForge:Plugins:Diagnostics:HeartbeatSeconds"],
            5,
            1,
            3600);

        var echoToConsole = bool.TryParse(
            context.Configuration["ConsoleForge:Plugins:Diagnostics:HeartbeatToConsole"],
            out var parsedEcho) && parsedEcho;

        context.Logger.LogInformation("Heartbeat worker started (every {Seconds}s).", intervalSeconds);

        var beats = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSeconds), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            beats++;
            context.ReportProgress($"heartbeat #{beats}");

            if (echoToConsole)
            {
                context.Output.WriteLine($"heartbeat #{beats}", Contracts.Output.OutputStyle.Muted);
            }

            context.Logger.LogDebug("Heartbeat #{Beats}.", beats);
        }
    }

    private static int ReadInt(string? text, int fallback, int minimum, int maximum) =>
        int.TryParse(text, out var value) ? Math.Clamp(value, minimum, maximum) : fallback;
}
