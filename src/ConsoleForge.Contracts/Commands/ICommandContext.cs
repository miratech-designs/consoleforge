using ConsoleForge.Contracts.Output;
using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Contracts.Workers;

using Microsoft.Extensions.Configuration;

namespace ConsoleForge.Contracts.Commands;

/// <summary>
/// Everything a command may use. Commands never reach for static state: the
/// context is the seam that makes them testable and host-agnostic (CLI mode
/// and interactive mode share the exact same implementation object graph).
/// </summary>
public interface ICommandContext
{
    IOutput Output { get; }

    IConfiguration Configuration { get; }

    IServiceProvider Services { get; }

    IPluginCatalog Plugins { get; }

    IWorkerMonitor Workers { get; }

    AppInfo App { get; }
}
