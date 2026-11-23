using System.Collections.ObjectModel;

using ConsoleForge.Contracts.Commands;

namespace ConsoleForge.Contracts.Cli;

/// <summary>Outcome of parsing a command line.</summary>
public sealed class ParseResult
{
    private ParseResult()
    {
    }

    public bool Success { get; private init; }

    public bool HelpRequested { get; private init; }

    public ParsedCommandLine? CommandLine { get; private init; }

    public string? Error { get; private init; }

    public static ParseResult Ok(ParsedCommandLine commandLine, bool helpRequested) =>
        new() { Success = true, CommandLine = commandLine, HelpRequested = helpRequested };

    /// <summary>No verb was supplied (for example only global options).</summary>
    public static ParseResult NoCommand() => new() { Success = true };

    public static ParseResult Failure(string error) => new() { Success = false, Error = error };
}

/// <summary>Immutable result of a successful parse.</summary>
public sealed class ParsedCommandLine
{
    public required ICommand Command { get; init; }

    public required string Verb { get; init; }

    public IReadOnlyList<string> Arguments { get; init; } = [];

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Options { get; init; } =
        new ReadOnlyDictionary<string, IReadOnlyList<string>>(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase));

    public bool HasOption(string name) => Options.ContainsKey(name);

    public string? GetOption(string name) =>
        Options.TryGetValue(name, out var values) && values.Count > 0 ? values[^1] : null;

    public IReadOnlyList<string> GetOptionValues(string name) =>
        Options.TryGetValue(name, out var values) ? values : [];

    /// <summary>Same switch semantics as <see cref="Commands.CommandInvocation.GetFlag"/>.</summary>
    public bool GetFlag(string name)
    {
        if (!Options.TryGetValue(name, out var values) || values.Count == 0)
        {
            return false;
        }

        var value = values[^1];
        return string.IsNullOrEmpty(value) || !bool.TryParse(value, out var parsed) || parsed;
    }
}
