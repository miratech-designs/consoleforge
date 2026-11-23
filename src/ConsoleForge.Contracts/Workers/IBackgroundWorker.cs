using ConsoleForge.Contracts.Output;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ConsoleForge.Contracts.Workers;

/// <summary>
/// A long-running unit of work managed by the host. Workers must honour
/// cancellation promptly and must not assume a UI is present.
/// </summary>
public interface IBackgroundWorker
{
    /// <summary>Stable identifier used by <c>worker start|stop|restart</c>.</summary>
    string Name { get; }

    string Description { get; }

    Task RunAsync(IWorkerContext context, CancellationToken cancellationToken);
}

/// <summary>Per-worker services and reporting channel.</summary>
public interface IWorkerContext
{
    IOutput Output { get; }

    ILogger Logger { get; }

    IConfiguration Configuration { get; }

    /// <summary>Publishes a heartbeat/status message visible to the host UI.</summary>
    void ReportProgress(string message, double? fraction = null);
}

public enum WorkerState
{
    Stopped,
    Starting,
    Running,
    Faulted,
}

/// <summary>Point-in-time worker state exposed to commands and the status bar.</summary>
public sealed record WorkerSnapshot(
    string Name,
    string Description,
    WorkerState State,
    DateTimeOffset? StartedAt,
    DateTimeOffset? LastHeartbeat,
    string? LastMessage,
    int RestartCount,
    string? LastError);

/// <summary>Read and control workers from commands (and later, other hosts).</summary>
public interface IWorkerMonitor
{
    IReadOnlyList<WorkerSnapshot> Snapshot();

    bool Start(string name);

    bool StopWorker(string name);

    bool RestartWorker(string name);
}
