using System.Text;

using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Output;

namespace ConsoleForge.App.Cli;

/// <summary>Renders help from command metadata. CLI and TUI share this output.</summary>
public static class HelpFormatter
{
    public static CommandResult Write(
        IOutput output,
        ICommandRegistry registry,
        AppInfo app,
        IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0)
        {
            WriteGeneral(output, registry, app);
            return CommandResult.Ok();
        }

        var verb = string.Join(' ', arguments);
        var command = registry.Find(verb);
        if (command is not null)
        {
            WriteCommand(output, command, app);
            return CommandResult.Ok();
        }

        var group = registry.Commands
            .Where(candidate => !candidate.Descriptor.Hidden &&
                                candidate.Descriptor.Name.StartsWith(verb, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (group.Length > 0)
        {
            WriteGroup(output, app, verb, group);
            return CommandResult.Ok();
        }

        return CommandResult.Usage($"Unknown command '{verb}'. Run 'help' to list commands.");
    }

    public static void WriteGeneral(IOutput output, ICommandRegistry registry, AppInfo app)
    {
        output.WriteLine($"{app.Name} {app.Version}", OutputStyle.Heading);
        output.WriteLine("Pluggable terminal host: run one command, or start the interactive shell.", OutputStyle.Muted);
        output.WriteLine();

        output.WriteLine("Usage", OutputStyle.Heading);
        output.WriteLine($"  {app.Name}                              Start the interactive shell");
        output.WriteLine($"  {app.Name} <command> [options]           Run one command and exit");
        output.WriteLine($"  {app.Name} help [command]                Show command help");
        output.WriteLine();

        output.WriteLine("Commands", OutputStyle.Heading);
        var rows = registry.Commands
            .Where(command => !command.Descriptor.Hidden)
            .Select(command => (IReadOnlyList<string>)new[] { command.Descriptor.Name, command.Descriptor.Summary })
            .ToList();

        output.WriteTable(Table.Of(null, ["Command", "Summary"], rows));
        output.WriteLine();

        output.WriteLine("Global options", OutputStyle.Heading);
        var optionRows = BootstrapOptions.GlobalOptions
            .Select(option => (IReadOnlyList<string>)new[]
            {
                option.DisplayName,
                option.Description ?? string.Empty,
            })
            .ToList();

        output.WriteTable(Table.Of(null, ["Option", "Description"], optionRows));
        output.WriteLine();
        output.WriteLine(
            $"Run '{app.Name} help <command>' for details. In the interactive shell press F1.",
            OutputStyle.Muted);
    }

    public static void WriteCommand(IOutput output, ICommand command, AppInfo app)
    {
        var descriptor = command.Descriptor;

        output.WriteLine(descriptor.Name, OutputStyle.Heading);
        output.WriteLine(descriptor.Summary);
        output.WriteLine();

        output.WriteLine("Usage", OutputStyle.Heading);
        output.WriteLine("  " + BuildUsage(app, descriptor));
        output.WriteLine();

        if (!string.IsNullOrWhiteSpace(descriptor.Description))
        {
            output.WriteLine(descriptor.Description);
            output.WriteLine();
        }

        if (descriptor.Arguments.Count > 0)
        {
            output.WriteLine("Arguments", OutputStyle.Heading);
            var arguments = descriptor.Arguments
                .Select(argument => (IReadOnlyList<string>)new[]
                {
                    argument.Name,
                    argument.Required ? "required" : "optional",
                    argument.Description ?? string.Empty,
                })
                .ToList();

            output.WriteTable(Table.Of(null, ["Name", "Required", "Description"], arguments));
            output.WriteLine();
        }

        output.WriteLine("Options", OutputStyle.Heading);
        var options = descriptor.Options
            .Concat(BootstrapOptions.GlobalOptions)
            .Select(option => (IReadOnlyList<string>)new[]
            {
                option.DisplayName,
                option.Description ?? string.Empty,
            })
            .ToList();

        output.WriteTable(Table.Of(null, ["Option", "Description"], options));

        if (descriptor.Examples.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Examples", OutputStyle.Heading);
            foreach (var example in descriptor.Examples)
            {
                output.WriteLine("  " + example);
            }
        }

        if (descriptor.Aliases.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("Aliases: " + string.Join(", ", descriptor.Aliases), OutputStyle.Muted);
        }
    }

    public static string BuildUsage(AppInfo app, CommandDescriptor descriptor)
    {
        var builder = new StringBuilder(app.Name);
        builder.Append(' ').Append(descriptor.Name);

        foreach (var argument in descriptor.Arguments)
        {
            builder.Append(' ')
                .Append(argument.Required ? '<' : '[')
                .Append(argument.Name)
                .Append(argument.Required ? '>' : ']');
        }

        if (descriptor.Options.Count > 0)
        {
            builder.Append(" [options]");
        }

        return builder.ToString();
    }

    private static void WriteGroup(IOutput output, AppInfo app, string prefix, IReadOnlyList<ICommand> commands)
    {
        output.WriteLine($"{app.Name} {prefix} *", OutputStyle.Heading);
        output.WriteLine();

        var rows = commands
            .Select(command => (IReadOnlyList<string>)new[] { command.Descriptor.Name, command.Descriptor.Summary })
            .ToList();

        output.WriteTable(Table.Of(null, ["Command", "Summary"], rows));
    }
}
