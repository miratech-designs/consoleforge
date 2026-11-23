using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Output;
using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Contracts.Workers;

using Microsoft.Extensions.Configuration;

namespace ConsoleForge.App;

internal sealed class CommandContext : ICommandContext
{
    public CommandContext(
        IOutput output,
        IConfiguration configuration,
        IServiceProvider services,
        IPluginCatalog plugins,
        IWorkerMonitor workers,
        AppInfo app)
    {
        Output = output;
        Configuration = configuration;
        Services = services;
        Plugins = plugins;
        Workers = workers;
        App = app;
    }

    public IOutput Output { get; }

    public IConfiguration Configuration { get; }

    public IServiceProvider Services { get; }

    public IPluginCatalog Plugins { get; }

    public IWorkerMonitor Workers { get; }

    public AppInfo App { get; }
}
