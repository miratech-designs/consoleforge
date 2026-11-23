using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Tui;

namespace ConsoleForge.App.Tui;

internal static class ShellHelp
{
    public static List<StyledLine> Build(ICommandRegistry registry, ICommandContext context, TuiTheme theme)
    {
        var lines = new List<StyledLine>
        {
            new("Keyboard", theme.Heading),
            new("  Enter          run the command", theme.Text),
            new("  Tab            complete a command or --option", theme.Text),
            new("  ↑ / ↓          history (or scroll this help)", theme.Text),
            new("  PgUp / PgDn    scroll output", theme.Text),
            new("  Ctrl+A/E       start / end of line", theme.Text),
            new("  Ctrl+U/K/W     delete to start / end / word", theme.Text),
            new("  Alt+← / →      move by word", theme.Text),
            new("  Ctrl+L         clear output", theme.Text),
            new("  Ctrl+C         cancel a running command", theme.Text),
            new("  Ctrl+Q / F10   quit", theme.Text),
            new(string.Empty, theme.Text),
            new("Commands", theme.Heading),
        };

        foreach (var command in registry.Commands.Where(command => !command.Descriptor.Hidden))
        {
            var name = command.Descriptor.Name.Length > 26
                ? command.Descriptor.Name[..26]
                : command.Descriptor.Name;

            lines.Add(new StyledLine(
                $"  {name,-26}  {command.Descriptor.Summary}",
                theme.Text));
        }

        lines.Add(new(string.Empty, theme.Text));
        lines.Add(new("Plugins", theme.Heading));

        foreach (var plugin in context.Plugins.Plugins)
        {
            var state = plugin.State switch
            {
                PluginState.Loaded => "loaded",
                PluginState.Disabled => "disabled",
                _ => "failed: " + plugin.Error,
            };

            lines.Add(new StyledLine(
                $"  {plugin.Id,-14} {plugin.Version,-9} {state}",
                plugin.State == PluginState.Failed ? theme.Error : theme.Muted));
        }

        lines.Add(new(string.Empty, theme.Text));
        lines.Add(new("Esc or F1 closes this panel.", theme.Muted));
        return lines;
    }
}
