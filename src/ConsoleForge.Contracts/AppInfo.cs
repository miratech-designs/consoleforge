namespace ConsoleForge.Contracts;

/// <summary>Identity of the running host. Populated once at startup.</summary>
public sealed record AppInfo(
    string Name,
    string Version,
    string DataDirectory,
    string LogDirectory,
    bool Interactive,
    DateTimeOffset StartedAt,
    IReadOnlyList<string> CommandLine);
