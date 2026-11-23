using ConsoleForge.App.Cli;
using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Output;

namespace ConsoleForge.App.Commands;

public sealed class HelpCommand : ICommand
{
    private readonly ICommandRegistry _registry;
    private readonly AppInfo _app;

    public HelpCommand(ICommandRegistry registry, AppInfo app)
    {
        _registry = registry;
        _app = app;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "help",
        Aliases = ["?"],
        Summary = "Show general help or help for one command.",
        Description = "Without arguments the full command list is shown. With a command name (including " +
                      "groups such as 'customer') detailed usage is printed.",
        Arguments = [new CommandArgument("command", "Command or group to describe.", Required: false)],
        Examples =
        [
            "consoleforge help",
            "consoleforge help customer list",
        ],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken) =>
        Task.FromResult(HelpFormatter.Write(context.Output, _registry, _app, invocation.Arguments));
}

public sealed class CommandsCommand : ICommand
{
    private readonly ICommandRegistry _registry;

    public CommandsCommand(ICommandRegistry registry)
    {
        _registry = registry;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "commands",
        Summary = "List every registered command as a table.",
        Options = [new CommandOption("all", null, "Include hidden commands.")],
        Examples = ["consoleforge commands"],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        var includeHidden = invocation.GetFlag("all");
        var rows = _registry.Commands
            .Where(command => includeHidden || !command.Descriptor.Hidden)
            .Select(command => (IReadOnlyList<string>)new[]
            {
                command.Descriptor.Name,
                command.Descriptor.Summary,
            })
            .ToList();

        context.Output.WriteTable(Table.Of("Commands", ["Command", "Summary"], rows));
        return Task.FromResult(CommandResult.Ok());
    }
}

public sealed class VersionCommand : ICommand
{
    private readonly AppInfo _app;

    public VersionCommand(AppInfo app)
    {
        _app = app;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "version",
        Summary = "Show host, runtime and platform versions.",
        Examples = ["consoleforge version"],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (context.Output.JsonMode)
        {
            context.Output.WriteJson(new
            {
                app = _app.Name,
                version = _app.Version,
                dotnet = Output.RuntimeInfo.DotnetVersion,
                os = Output.RuntimeInfo.OperatingSystem,
                architecture = Output.RuntimeInfo.Architecture,
                interactive = _app.Interactive,
            });

            return Task.FromResult(CommandResult.Ok());
        }

        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "Application", $"{_app.Name} {_app.Version}" },
            new[] { ".NET", Output.RuntimeInfo.DotnetVersion },
            new[] { "OS", Output.RuntimeInfo.OperatingSystem },
            new[] { "Architecture", Output.RuntimeInfo.Architecture },
            new[] { "Mode", _app.Interactive ? "interactive" : "one-shot" },
        };

        context.Output.WriteTable(Table.Of(null, ["Key", "Value"], rows));
        return Task.FromResult(CommandResult.Ok());
    }
}

public sealed class ConfigCommand : ICommand
{
    private readonly AppInfo _app;
    private readonly Contracts.Plugins.IPluginCatalog _plugins;
    private readonly Data.ISqlConnectionFactory _connectionFactory;
    private readonly Data.SqlServerOptions _options;

    public ConfigCommand(
        AppInfo app,
        Contracts.Plugins.IPluginCatalog plugins,
        Data.ISqlConnectionFactory connectionFactory,
        Data.SqlServerOptions options)
    {
        _app = app;
        _plugins = plugins;
        _connectionFactory = connectionFactory;
        _options = options;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "config",
        Summary = "Show effective, non-secret configuration.",
        Examples = ["consoleforge config"],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;

        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "Data directory", _app.DataDirectory },
            new[] { "Log directory", _app.LogDirectory },
            new[] { "Data provider", _options.Provider },
            new[] { "Connection", _connectionFactory.Describe() },
            new[] { "Command timeout", $"{_options.CommandTimeoutSeconds}s" },
            new[] { "Connect timeout", $"{_options.ConnectTimeoutSeconds}s" },
            new[] { "Retry", _options.EnableRetry ? $"enabled ({_options.MaxRetryAttempts} attempts)" : "disabled" },
            new[] { "Plugins", $"{_plugins.Plugins.Count(plugin => plugin.State == Contracts.Plugins.PluginState.Loaded)} loaded / {_plugins.Plugins.Count} discovered" },
            new[] { "Mode", _app.Interactive ? "interactive" : "one-shot" },
        };

        var workers = context.Workers.Snapshot();
        rows.Add(new[] { "Workers", $"{workers.Count} registered" });

        context.Output.WriteTable(Table.Of("Effective configuration", ["Setting", "Value"], rows));
        context.Output.WriteLine(
            "Secrets are never printed. Override settings with CONSOLEFORGE_* environment variables or --config.",
            OutputStyle.Muted);

        return Task.FromResult(CommandResult.Ok());
    }
}

public sealed class ClearCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "clear",
        Aliases = ["cls"],
        Summary = "Clear the screen or scrollback.",
        Examples = ["clear"],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        context.Output.Clear();
        return Task.FromResult(CommandResult.Ok());
    }
}

public sealed class ExitCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "exit",
        Aliases = ["quit", "q"],
        Summary = "Leave the interactive shell (or finish a one-shot run).",
        Examples = ["exit"],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken) =>
        Task.FromResult(CommandResult.Ok("Bye."));
}
