namespace ConsoleForge.Contracts.Commands;

/// <summary>
/// An option accepted by a command. Options are declared, never parsed ad hoc,
/// so help output, completion and validation stay in sync automatically.
/// </summary>
/// <param name="Name">Long name without the leading dashes (for example <c>limit</c>).</param>
/// <param name="ShortName">Optional single-character alias (for example <c>n</c>).</param>
/// <param name="Description">Help text.</param>
/// <param name="RequiresValue">True when the option consumes the next token.</param>
/// <param name="Repeatable">True when the option may be supplied more than once.</param>
public sealed record CommandOption(
    string Name,
    string? ShortName = null,
    string? Description = null,
    bool RequiresValue = false,
    bool Repeatable = false)
{
    /// <summary>Rendered form, for example <c>--limit &lt;value&gt;</c>.</summary>
    public string DisplayName => RequiresValue ? $"--{Name} <value>" : $"--{Name}";
}
