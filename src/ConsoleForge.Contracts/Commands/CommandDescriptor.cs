namespace ConsoleForge.Contracts.Commands;

/// <summary>
/// Declarative metadata for a command. Use multi-word names for grouping:
/// <c>customer list</c> is invoked as <c>consoleforge customer list</c> and in
/// the interactive shell as <c>customer list</c>.
/// </summary>
public sealed class CommandDescriptor
{
    /// <summary>Space-separated verb path, for example <c>customer list</c>.</summary>
    public required string Name { get; init; }

    /// <summary>One-line description used by help and completion.</summary>
    public required string Summary { get; init; }

    /// <summary>Optional long description shown by <c>help &lt;command&gt;</c>.</summary>
    public string? Description { get; init; }

    public IReadOnlyList<CommandArgument> Arguments { get; init; } = [];

    public IReadOnlyList<CommandOption> Options { get; init; } = [];

    public IReadOnlyList<string> Examples { get; init; } = [];

    /// <summary>Additional verb paths that map to the same command.</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>Hidden commands stay out of help and completion but remain callable.</summary>
    public bool Hidden { get; init; }

    public string[] NameSegments => Name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>All verbs this descriptor answers to, including aliases.</summary>
    public IEnumerable<string> Verbs => new[] { Name }.Concat(Aliases);
}
