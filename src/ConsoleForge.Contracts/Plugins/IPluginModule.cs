using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ConsoleForge.Contracts.Plugins;

/// <summary>Runtime identity of a plugin assembly.</summary>
public sealed class PluginDescriptor
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public Version Version { get; init; } = new(1, 0, 0);
}

/// <summary>
/// Entry point of a plugin assembly. The host instantiates every public,
/// parameterless implementation it finds and calls <see cref="Register"/> once,
/// before the service provider is built.
/// </summary>
public interface IPluginModule
{
    PluginDescriptor Descriptor { get; }

    void Register(IPluginRegistrationContext context);
}

/// <summary>
/// Registration surface handed to plugins. Plugins can add arbitrary services,
/// commands and background workers; they cannot reach the built provider, which
/// keeps startup ordering deterministic.
/// </summary>
public interface IPluginRegistrationContext
{
    PluginDescriptor Plugin { get; }

    IServiceCollection Services { get; }

    IConfiguration Configuration { get; }

    /// <summary>Registers a command as a singleton service.</summary>
    void AddCommand<TCommand>()
        where TCommand : class, ICommand;

    /// <summary>Registers a background worker as a singleton service.</summary>
    void AddWorker<TWorker>()
        where TWorker : class, IBackgroundWorker;
}
