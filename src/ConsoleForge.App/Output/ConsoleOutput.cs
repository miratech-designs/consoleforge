using System.Text.Json;

using ConsoleForge.Contracts.Output;
using ConsoleForge.Tui;

namespace ConsoleForge.App.Output;

/// <summary>One-shot CLI output: ANSI colors when enabled, plain text otherwise.</summary>
public sealed class ConsoleOutput : IOutput
{
    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;
    private readonly bool _color;

    public ConsoleOutput(TextWriter stdout, TextWriter stderr, bool jsonMode, bool color)
    {
        _stdout = stdout ?? throw new ArgumentNullException(nameof(stdout));
        _stderr = stderr ?? throw new ArgumentNullException(nameof(stderr));
        JsonMode = jsonMode;
        _color = color;
    }

    public bool JsonMode { get; }

    public void Write(string text) => _stdout.Write(text);

    public void WriteLine() => _stdout.WriteLine();

    public void WriteLine(string text) => _stdout.WriteLine(text);

    public void WriteLine(string text, OutputStyle style) =>
        _stdout.WriteLine(Paint(text, style));

    public void WriteError(string text) => _stderr.WriteLine(Paint(text, OutputStyle.Error));

    public void WriteWarning(string text) => _stderr.WriteLine(Paint(text, OutputStyle.Warning));

    public void WriteSuccess(string text) => _stdout.WriteLine(Paint(text, OutputStyle.Success));

    public void WriteTable(Table table)
    {
        var width = GetConsoleWidth();
        foreach (var line in TableRenderer.RenderPlain(table, width))
        {
            _stdout.WriteLine(line.Text.TrimEnd());
        }
    }

    public void WriteJson<T>(T value, JsonSerializerOptions? options = null) =>
        _stdout.WriteLine(JsonSerializer.Serialize(value, options ?? JsonDefaults.Options));

    public void Clear()
    {
        if (!_color)
        {
            return;
        }

        _stdout.Write("\u001b[2J\u001b[H");
        _stdout.Flush();
    }

    private string Paint(string text, OutputStyle style)
    {
        if (!_color)
        {
            return text;
        }

        var code = style switch
        {
            OutputStyle.Error => "\u001b[31m",
            OutputStyle.Success => "\u001b[32m",
            OutputStyle.Warning => "\u001b[33m",
            OutputStyle.Accent => "\u001b[36m",
            OutputStyle.Muted => "\u001b[90m",
            OutputStyle.Heading => "\u001b[1m",
            _ => string.Empty,
        };

        return code.Length == 0 ? text : code + text + "\u001b[0m";
    }

    private static int GetConsoleWidth()
    {
        try
        {
            var width = Console.WindowWidth;
            if (width > 20)
            {
                return Math.Min(width, 160);
            }
        }
        catch (Exception)
        {
            // Redirected output.
        }

        return 120;
    }
}
