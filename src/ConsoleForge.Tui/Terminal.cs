using System.Text;

namespace ConsoleForge.Tui;

/// <summary>
/// ANSI terminal driver: alternate screen, cursor management and a diffed
/// renderer. Platform-specific work is limited to enabling VT processing on
/// Windows; everywhere else ANSI is native.
/// </summary>
public sealed class Terminal : IDisposable
{
    private const int StdOutputHandle = -11;
    private const uint EnableVirtualTerminalProcessing = 0x0004;

    private readonly TextWriter _output;
    private readonly ColorMode _colorMode;
    private readonly bool _interactive;
    private ScreenBuffer? _previous;
    private bool _entered;
    private bool _cursorVisible = true;
    private int _cursorX = -1;
    private int _cursorY = -1;

    public Terminal(TextWriter output, ColorMode colorMode, bool interactive)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _colorMode = colorMode;
        _interactive = interactive;
    }

    public ColorMode Mode => _colorMode;

    public bool IsInteractive => _interactive;

    public (int Width, int Height) GetSize()
    {
        if (!_interactive)
        {
            return (100, 30);
        }

        try
        {
            var width = Console.WindowWidth;
            var height = Console.WindowHeight;
            if (width > 0 && height > 0)
            {
                return (width, height);
            }
        }
        catch (Exception)
        {
            // Redirected or headless: use a sensible fallback.
        }

        return (100, 30);
    }

    public void Enter()
    {
        if (!_interactive || _entered)
        {
            return;
        }

        EnableVt();
        _output.Write("\u001b[?1049h\u001b[?25l\u001b[2J\u001b[H");
        _output.Flush();
        _entered = true;
    }

    public void Exit()
    {
        if (!_entered)
        {
            return;
        }

        _output.Write("\u001b[0m\u001b[?25h\u001b[?1049l");
        _output.Flush();
        _entered = false;
    }

    /// <summary>Emits only changed cells, batching SGR and cursor moves.</summary>
    public void Render(ScreenBuffer frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        if (!_interactive)
        {
            return;
        }

        if (_previous is null || _previous.Width != frame.Width || _previous.Height != frame.Height)
        {
            _previous = new ScreenBuffer(frame.Width, frame.Height);
            _output.Write("\u001b[0m\u001b[2J");
            _cursorX = -1;
            _cursorY = -1;
        }

        var builder = new StringBuilder(frame.Width * Math.Max(1, frame.Height) / 2);
        var currentStyle = Style.Default;
        var styleWrite = false;
        var lastX = -1;
        var lastY = -1;

        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                var cell = frame.Get(x, y);
                if (cell.Equals(_previous.Get(x, y)))
                {
                    continue;
                }

                if (x != lastX || y != lastY)
                {
                    builder.Append("\u001b[")
                        .Append(y + 1)
                        .Append(';')
                        .Append(x + 1)
                        .Append('H');
                }

                if (!styleWrite || !cell.Style.Equals(currentStyle))
                {
                    cell.Style.AppendSgr(builder, _colorMode);
                    currentStyle = cell.Style;
                    styleWrite = true;
                }

                builder.Append(cell.Character == '\0' ? ' ' : cell.Character);
                lastX = x + 1;
                lastY = y;
                _previous.Set(x, y, cell.Character, cell.Style);
            }
        }

        if (builder.Length == 0)
        {
            return;
        }

        builder.Append("\u001b[0m");
        _output.Write(builder.ToString());
        _output.Flush();
        _cursorX = lastX;
        _cursorY = lastY;
    }

    public void SetCursor(int x, int y, bool visible)
    {
        if (!_interactive)
        {
            return;
        }

        var builder = new StringBuilder(32);
        if (visible != _cursorVisible)
        {
            builder.Append(visible ? "\u001b[?25h" : "\u001b[?25l");
            _cursorVisible = visible;
        }

        if (visible && (x != _cursorX || y != _cursorY))
        {
            builder.Append("\u001b[")
                .Append(y + 1)
                .Append(';')
                .Append(x + 1)
                .Append('H');
            _cursorX = x;
            _cursorY = y;
        }

        if (builder.Length > 0)
        {
            _output.Write(builder.ToString());
            _output.Flush();
        }
    }

    public void Dispose() => Exit();

    public static ColorMode DetectColorMode(string? configured, bool noColor, bool interactive)
    {
        if (noColor || !interactive)
        {
            return ColorMode.None;
        }

        if (!string.IsNullOrWhiteSpace(configured) &&
            !configured.Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return configured.ToLowerInvariant() switch
            {
                "truecolor" or "24bit" => ColorMode.TrueColor,
                "ansi256" or "256" => ColorMode.Ansi256,
                "ansi16" or "16" => ColorMode.Ansi16,
                "none" or "off" => ColorMode.None,
                _ => ColorMode.Ansi256,
            };
        }

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR")))
        {
            return ColorMode.None;
        }

        var colorTerm = Environment.GetEnvironmentVariable("COLORTERM") ?? string.Empty;
        if (colorTerm.Contains("truecolor", StringComparison.OrdinalIgnoreCase) ||
            colorTerm.Contains("24bit", StringComparison.OrdinalIgnoreCase))
        {
            return ColorMode.TrueColor;
        }

        var term = Environment.GetEnvironmentVariable("TERM") ?? string.Empty;
        if (term.Contains("256", StringComparison.OrdinalIgnoreCase))
        {
            return ColorMode.Ansi256;
        }

        return ColorMode.Ansi16;
    }

    private static void EnableVt()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        EnableWindowsVt();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void EnableWindowsVt()
    {
        try
        {
            var handle = GetStdHandle(StdOutputHandle);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                return;
            }

            if (GetConsoleMode(handle, out var mode))
            {
                SetConsoleMode(handle, mode | EnableVirtualTerminalProcessing);
            }
        }
        catch (Exception)
        {
            // Non-fatal: legacy consoles still render, just without color.
        }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetConsoleMode(IntPtr hConsoleHandle, out uint lpMode);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetConsoleMode(IntPtr hConsoleHandle, uint dwMode);
}
