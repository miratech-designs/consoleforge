using System.Collections.ObjectModel;

namespace ConsoleForge.Contracts.Commands;

/// <summary>
/// A parsed command line. Option keys are the canonical long names; option
/// values are stored as strings and exposed through typed helpers.
/// </summary>
public sealed class CommandInvocation
{
    public required ICommand Command { get; init; }

    /// <summary>The verb path that was actually typed.</summary>
    public required string Verb { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = [];

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Options { get; init; } =
        new ReadOnlyDictionary<string, IReadOnlyList<string>>(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));

    public CommandDescriptor Descriptor => Command.Descriptor;

    /// <summary>Last value supplied for an option, or <c>null</c>.</summary>
    public string? GetOption(string name) =>
        Options.TryGetValue(name, out var values) && values.Count > 0 ? values[^1] : null;

    public IReadOnlyList<string> GetOptionValues(string name) =>
        Options.TryGetValue(name, out var values) ? values : [];

    /// <summary>
    /// True for a switch. Supports explicit <c>--flag=false</c> for scripting.
    /// </summary>
    public bool GetFlag(string name)
    {
        if (!Options.TryGetValue(name, out var values) || values.Count == 0)
        {
            return false;
        }

        var value = values[^1];
        return string.IsNullOrEmpty(value) || !bool.TryParse(value, out var parsed) || parsed;
    }

    public int GetIntOption(string name, int fallback)
    {
        var value = GetOption(name);
        return int.TryParse(value, out var parsed) ? parsed : fallback;
    }

    public string? GetArgument(int index) =>
        index >= 0 && index < Arguments.Count ? Arguments[index] : null;

    public bool TryGetIntArgument(int index, out int value)
    {
        value = 0;
        var text = GetArgument(index);
        return int.TryParse(text, out value);
    }

    public string Usage(string appName)
    {
        var verb = Descriptor.Name;
        var arguments = Descriptor.Arguments.Count == 0
            ? string.Empty
            : " " + string.Join(' ', Descriptor.Arguments.Select(a => a.Required ? $"<{a.Name}>" : $"[{a.Name}]"));
        var options = Descriptor.Options.Count == 0
            ? string.Empty
            : " [options]";
        return $"{appName} {verb}{arguments}{options}";
    }
}
