using System.Text.Json;

namespace ConsoleForge.Contracts.Output;

/// <summary>Semantic rendering roles. The host decides how each style is displayed.</summary>
public enum OutputStyle
{
    Default,
    Muted,
    Accent,
    Success,
    Warning,
    Error,
    Heading,
}

/// <summary>
/// The only way commands produce output. Implementations exist for one-shot CLI
/// consoles and for the interactive TUI, so commands need no terminal knowledge.
/// </summary>
public interface IOutput
{
    /// <summary>True when the host was asked to emit machine-readable JSON.</summary>
    bool JsonMode { get; }

    void Write(string text);

    void WriteLine();

    void WriteLine(string text);

    void WriteLine(string text, OutputStyle style);

    void WriteError(string text);

    void WriteWarning(string text);

    void WriteSuccess(string text);

    void WriteTable(Table table);

    void WriteJson<T>(T value, JsonSerializerOptions? options = null);

    void Clear();
}
