namespace ConsoleForge.Contracts.Commands;

/// <summary>A positional argument accepted by a command.</summary>
public sealed record CommandArgument(string Name, string? Description = null, bool Required = true);
