using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Output;
using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Contracts.Workers;

namespace ConsoleForge.Plugins.Diagnostics.Commands;

public sealed class EchoCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "echo",
        Summary = "Print arguments; useful for checking quoting and options.",
        Arguments = [new CommandArgument("text", "Text to print. Multiple words are joined with spaces.", Required: false)],
        Options =
        [
            new CommandOption("upper", "u", "Convert the output to upper case."),
            new CommandOption("repeat", "n", "Print the text this many times (1-100).", RequiresValue: true),
            new CommandOption("fail", null, "Return exit code 1 after printing (script testing)."),
        ],
        Examples =
        [
            "echo hello world",
            "echo --upper --repeat 3 hello",
        ],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;

        var text = string.Join(' ', invocation.Arguments);
        if (invocation.GetFlag("upper"))
        {
            text = text.ToUpperInvariant();
        }

        var repeat = Math.Clamp(invocation.GetIntOption("repeat", 1), 1, 100);
        for (var index = 0; index < repeat; index++)
        {
            context.Output.WriteLine(text);
        }

        return Task.FromResult(invocation.GetFlag("fail")
            ? CommandResult.Fail("echo --fail requested a failure.")
            : CommandResult.Ok());
    }
}

public sealed class SysInfoCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "sysinfo",
        Summary = "Show host, runtime, process and plugin information.",
        Options = [new CommandOption("json", null, "Emit JSON (also available as a global option).")],
        Examples = ["sysinfo"],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        _ = invocation;
        _ = cancellationToken;

        using var process = Process.GetCurrentProcess();
        var uptime = DateTimeOffset.UtcNow - context.App.StartedAt;

        if (context.Output.JsonMode)
        {
            context.Output.WriteJson(new
            {
                app = context.App.Name,
                version = context.App.Version,
                runtime = RuntimeInformation.FrameworkDescription,
                os = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                processors = Environment.ProcessorCount,
                workingSetBytes = Environment.WorkingSet,
                gcTotalMemoryBytes = GC.GetTotalMemory(forceFullCollection: false),
                processId = Environment.ProcessId,
                uptimeSeconds = (int)uptime.TotalSeconds,
                dataDirectory = context.App.DataDirectory,
                logDirectory = context.App.LogDirectory,
                plugins = context.Plugins.Plugins.Select(plugin => new
                {
                    plugin.Id,
                    plugin.Version,
                    state = plugin.State.ToString(),
                    plugin.CommandCount,
                    plugin.WorkerCount,
                }),
            });

            return Task.FromResult(CommandResult.Ok());
        }

        var rows = new List<IReadOnlyList<string>>
        {
            new[] { "Host", $"{context.App.Name} {context.App.Version}" },
            new[] { "Runtime", RuntimeInformation.FrameworkDescription },
            new[] { "OS", RuntimeInformation.OSDescription },
            new[] { "Architecture", RuntimeInformation.ProcessArchitecture.ToString() },
            new[] { "Processors", Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture) },
            new[] { "Process id", Environment.ProcessId.ToString(CultureInfo.InvariantCulture) },
            new[] { "Working set", FormatBytes(process.WorkingSet64) },
            new[] { "Managed memory", FormatBytes(GC.GetTotalMemory(forceFullCollection: false)) },
            new[] { "Uptime", $"{(int)uptime.TotalMinutes}m {uptime.Seconds}s" },
            new[] { "Data directory", context.App.DataDirectory },
            new[] { "Log directory", context.App.LogDirectory },
            new[] { "Plugins", $"{context.Plugins.Plugins.Count(plugin => plugin.State == PluginState.Loaded)} loaded / {context.Plugins.Plugins.Count} discovered" },
        };

        context.Output.WriteTable(Table.Of("System", ["Property", "Value"], rows));
        return Task.FromResult(CommandResult.Ok());
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{value:0.#} {units[unit]}");
    }
}

public sealed class PluginsCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "plugins",
        Summary = "List discovered plugins, their state and contributions.",
        Examples = ["plugins"],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        _ = invocation;
        _ = cancellationToken;

        if (context.Output.JsonMode)
        {
            context.Output.WriteJson(context.Plugins.Plugins.Select(plugin => new
            {
                plugin.Id,
                plugin.Name,
                plugin.Version,
                state = plugin.State.ToString(),
                plugin.Directory,
                plugin.CommandCount,
                plugin.WorkerCount,
                plugin.Error,
            }));

            return Task.FromResult(CommandResult.Ok());
        }

        if (context.Plugins.Plugins.Count == 0)
        {
            context.Output.WriteLine(
                $"No plugins were discovered. Looked in configured paths and '{Path.Combine(AppContext.BaseDirectory, "plugins")}'.",
                OutputStyle.Muted);

            return Task.FromResult(CommandResult.Ok());
        }

        var rows = context.Plugins.Plugins
            .Select(plugin => (IReadOnlyList<string>)new[]
            {
                plugin.Id,
                plugin.Version,
                plugin.State.ToString().ToLowerInvariant(),
                plugin.CommandCount.ToString(CultureInfo.InvariantCulture),
                plugin.WorkerCount.ToString(CultureInfo.InvariantCulture),
                plugin.Error ?? plugin.Directory,
            })
            .ToList();

        context.Output.WriteTable(Table.Of(
            "Plugins",
            ["Id", "Version", "State", "Commands", "Workers", "Detail"],
            rows));

        return Task.FromResult(CommandResult.Ok());
    }
}

public sealed class WorkerCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "worker",
        Summary = "List, start, stop or restart plugin background workers.",
        Arguments =
        [
            new CommandArgument("action", "One of: list, start, stop, restart.", Required: false),
            new CommandArgument("name", "Worker name for start, stop and restart.", Required: false),
        ],
        Examples =
        [
            "worker list",
            "worker start heartbeat",
            "worker restart heartbeat",
        ],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;

        var action = (invocation.GetArgument(0) ?? "list").ToLowerInvariant();
        var name = invocation.GetArgument(1);

        switch (action)
        {
            case "list":
                WriteList(context);
                return Task.FromResult(CommandResult.Ok());

            case "start":
            case "stop":
            case "restart":
                if (string.IsNullOrWhiteSpace(name))
                {
                    return Task.FromResult(CommandResult.Usage($"'{action}' requires a worker name. Use 'worker list'."));
                }

                var changed = action switch
                {
                    "start" => context.Workers.Start(name),
                    "stop" => context.Workers.StopWorker(name),
                    _ => context.Workers.RestartWorker(name),
                };

                if (!changed)
                {
                    return Task.FromResult(CommandResult.Fail($"Worker '{name}' was not found or is already in that state."));
                }

                if (context.Output.JsonMode)
                {
                    context.Output.WriteJson(new { worker = name, action, requested = true });
                }
                else
                {
                    context.Output.WriteSuccess($"Worker '{name}': {action} requested.");
                }

                return Task.FromResult(CommandResult.Ok());

            default:
                return Task.FromResult(CommandResult.Usage(
                    $"Unknown worker action '{action}'. Use list, start, stop or restart."));
        }
    }

    private static void WriteList(ICommandContext context)
    {
        var workers = context.Workers.Snapshot();
        if (workers.Count == 0)
        {
            context.Output.WriteLine("No background workers are registered.", OutputStyle.Muted);
            return;
        }

        if (context.Output.JsonMode)
        {
            context.Output.WriteJson(workers.Select(worker => new
            {
                worker.Name,
                worker.Description,
                state = worker.State.ToString().ToLowerInvariant(),
                worker.StartedAt,
                worker.LastHeartbeat,
                worker.LastMessage,
                worker.RestartCount,
                worker.LastError,
            }));

            return;
        }

        var rows = workers
            .Select(worker => (IReadOnlyList<string>)new[]
            {
                worker.Name,
                worker.State.ToString().ToLowerInvariant(),
                worker.RestartCount.ToString(CultureInfo.InvariantCulture),
                worker.LastHeartbeat?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "-",
                worker.LastMessage ?? string.Empty,
            })
            .ToList();

        context.Output.WriteTable(Table.Of(
            "Workers",
            ["Name", "State", "Restarts", "Heartbeat", "Message"],
            rows));

        if (workers.All(worker => worker.State == WorkerState.Stopped))
        {
            context.Output.WriteLine(
                "Workers run with --with-workers in CLI mode; in the shell use 'worker start <name>' or enable ConsoleForge:Workers:AutoStart.",
                OutputStyle.Muted);
        }
    }
}

public sealed class SleepCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "sleep",
        Summary = "Wait for the given number of seconds (cancellable with Ctrl+C).",
        Arguments = [new CommandArgument("seconds", "Seconds to wait, 0.1 to 3600.")],
        Examples = ["sleep 2.5"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (!double.TryParse(
                invocation.GetArgument(0),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var seconds) ||
            seconds is < 0.1 or > 3600)
        {
            return CommandResult.Usage("sleep expects a number of seconds between 0.1 and 3600.");
        }

        context.Output.WriteLine($"Sleeping for {seconds:0.##}s…", OutputStyle.Muted);
        await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
        return CommandResult.Ok("Awake.");
    }
}
