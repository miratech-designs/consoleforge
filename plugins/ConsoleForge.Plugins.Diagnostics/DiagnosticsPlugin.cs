using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Plugins.Diagnostics.Commands;
using ConsoleForge.Plugins.Diagnostics.Workers;

namespace ConsoleForge.Plugins.Diagnostics;

/// <summary>
/// Entry point discovered by the host's plugin loader. Registration only touches
/// the service collection; no command runs until the host asks for it.
/// </summary>
public sealed class DiagnosticsPlugin : IPluginModule
{
    public PluginDescriptor Descriptor { get; } = new()
    {
        Id = "diagnostics",
        Name = "ConsoleForge Diagnostics",
        Description = "Echo, environment information, plugin inventory and worker control.",
        Version = new Version(0, 1, 0),
    };

    public void Register(IPluginRegistrationContext context)
    {
        context.AddCommand<EchoCommand>();
        context.AddCommand<SysInfoCommand>();
        context.AddCommand<PluginsCommand>();
        context.AddCommand<WorkerCommand>();
        context.AddCommand<SleepCommand>();

        context.AddWorker<HeartbeatWorker>();
    }
}
