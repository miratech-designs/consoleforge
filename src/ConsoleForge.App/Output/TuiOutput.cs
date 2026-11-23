using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

using ConsoleForge.Contracts.Output;

namespace ConsoleForge.App.Output;

internal abstract record PendingOutput;

internal sealed record PendingText(string Text, OutputStyle Style) : PendingOutput;

internal sealed record PendingTable(Table Table) : PendingOutput;

internal sealed record PendingClear : PendingOutput;

/// <summary>
/// Thread-safe output for the interactive shell. Background workers and command
/// tasks enqueue; the UI loop drains on its own thread, so no command ever
/// touches the terminal directly.
/// </summary>
public sealed class TuiOutput : IOutput
{
    private readonly ConcurrentQueue<PendingOutput> _pending = new();
    private readonly object _gate = new();
    private readonly StringBuilder _partial = new();

    /// <summary>Interactive output is human-readable only; use CLI mode for JSON.</summary>
    public bool JsonMode => false;

    public void Write(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (_gate)
        {
            _partial.Append(text);
        }
    }

    public void WriteLine() => WriteLine(string.Empty);

    public void WriteLine(string text) => WriteLine(text, OutputStyle.Default);

    public void WriteLine(string text, OutputStyle style)
    {
        lock (_gate)
        {
            _partial.Append(text);
            var line = _partial.ToString();
            _partial.Clear();
            _pending.Enqueue(new PendingText(line, style));
        }
    }

    public void WriteError(string text) => WriteLine(text, OutputStyle.Error);

    public void WriteWarning(string text) => WriteLine(text, OutputStyle.Warning);

    public void WriteSuccess(string text) => WriteLine(text, OutputStyle.Success);

    public void WriteTable(Table table) => _pending.Enqueue(new PendingTable(table));

    public void WriteJson<T>(T value, JsonSerializerOptions? options = null)
    {
        var json = JsonSerializer.Serialize(value, options ?? JsonDefaults.Options);
        foreach (var line in json.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            WriteLine(line, OutputStyle.Muted);
        }
    }

    public void Clear() => _pending.Enqueue(new PendingClear());

    /// <summary>Flushes text written without a trailing newline (called when a command ends).</summary>
    public void FlushPartial()
    {
        lock (_gate)
        {
            if (_partial.Length == 0)
            {
                return;
            }

            _pending.Enqueue(new PendingText(_partial.ToString(), OutputStyle.Default));
            _partial.Clear();
        }
    }

    internal bool TryDequeue(out PendingOutput item) => _pending.TryDequeue(out item!);

    internal int PendingCount => _pending.Count;
}
