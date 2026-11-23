namespace ConsoleForge.Tui;

/// <summary>
/// Box-drawing and status glyphs. ASCII variants are used when the terminal
/// cannot be trusted with UTF-8 (legacy conhost, dumb terminals, --ascii).
/// </summary>
public sealed record TuiGlyphs(
    string TopLeft,
    string TopRight,
    string BottomLeft,
    string BottomRight,
    string Horizontal,
    string Vertical,
    string TeeLeft,
    string TeeRight,
    string Cross,
    string Prompt,
    string Ellipsis,
    string Bullet,
    string Check,
    string CrossMark,
    IReadOnlyList<string> Spinner)
{
    public static TuiGlyphs Unicode { get; } = new(
        TopLeft: "┌",
        TopRight: "┐",
        BottomLeft: "└",
        BottomRight: "┘",
        Horizontal: "─",
        Vertical: "│",
        TeeLeft: "├",
        TeeRight: "┤",
        Cross: "┼",
        Prompt: "❯",
        Ellipsis: "…",
        Bullet: "•",
        Check: "✓",
        CrossMark: "✗",
        Spinner: ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"]);

    public static TuiGlyphs Ascii { get; } = new(
        TopLeft: "+",
        TopRight: "+",
        BottomLeft: "+",
        BottomRight: "+",
        Horizontal: "-",
        Vertical: "|",
        TeeLeft: "+",
        TeeRight: "+",
        Cross: "+",
        Prompt: ">",
        Ellipsis: "...",
        Bullet: "*",
        Check: "OK",
        CrossMark: "x",
        Spinner: ["|", "/", "-", "\\"]);
}

/// <summary>Semantic styles for the whole application; widgets never hard-code colors.</summary>
public sealed record TuiTheme
{
    public required Style Background { get; init; }

    public required Style Text { get; init; }

    public required Style Muted { get; init; }

    public required Style Accent { get; init; }

    public required Style Success { get; init; }

    public required Style Warning { get; init; }

    public required Style Error { get; init; }

    public required Style Heading { get; init; }

    public required Style Header { get; init; }

    public required Style HeaderTitle { get; init; }

    public required Style StatusBar { get; init; }

    public required Style StatusKey { get; init; }

    public required Style Border { get; init; }

    public required Style Panel { get; init; }

    public required Style Input { get; init; }

    public required Style InputPrompt { get; init; }

    public required Style Selection { get; init; }

    public required TuiGlyphs Glyphs { get; init; }

    public bool IsMonochrome { get; init; }

    public static TuiTheme Dark { get; } = new()
    {
        Background = new Style(Palette.Text, Palette.Background),
        Text = new Style(Palette.Text, null),
        Muted = new Style(Palette.Muted, null),
        Accent = new Style(Palette.Accent, null),
        Success = new Style(Palette.Success, null),
        Warning = new Style(Palette.Warning, null),
        Error = new Style(Palette.Error, null),
        Heading = new Style(Palette.White, null, TextStyle.Bold),
        Header = new Style(Palette.Text, Palette.Header),
        HeaderTitle = new Style(Palette.White, Palette.Header, TextStyle.Bold),
        StatusBar = new Style(Palette.Muted, Palette.Header),
        StatusKey = new Style(Palette.Accent, Palette.Header),
        Border = new Style(Palette.Border, null),
        Panel = new Style(Palette.Text, Palette.Panel),
        Input = new Style(Palette.Text, null),
        InputPrompt = new Style(Palette.Accent, null, TextStyle.Bold),
        Selection = new Style(Palette.White, Palette.Selection),
        Glyphs = TuiGlyphs.Unicode,
    };

    /// <summary>No color and ASCII glyphs: safe over SSH, CI logs and screen readers.</summary>
    public static TuiTheme Mono { get; } = new()
    {
        Background = Style.Default,
        Text = Style.Default,
        Muted = new Style(null, null, TextStyle.Dim),
        Accent = new Style(null, null, TextStyle.Bold),
        Success = Style.Default,
        Warning = new Style(null, null, TextStyle.Bold),
        Error = new Style(null, null, TextStyle.Bold),
        Heading = new Style(null, null, TextStyle.Bold),
        Header = new Style(null, null, TextStyle.Reverse),
        HeaderTitle = new Style(null, null, TextStyle.Reverse | TextStyle.Bold),
        StatusBar = new Style(null, null, TextStyle.Reverse),
        StatusKey = new Style(null, null, TextStyle.Reverse | TextStyle.Bold),
        Border = new Style(null, null, TextStyle.Dim),
        Panel = Style.Default,
        Input = Style.Default,
        InputPrompt = new Style(null, null, TextStyle.Bold),
        Selection = new Style(null, null, TextStyle.Reverse),
        Glyphs = TuiGlyphs.Ascii,
        IsMonochrome = true,
    };

    /// <summary>Maps a semantic output style to a theme style.</summary>
    public Style For(Contracts.Output.OutputStyle style) => style switch
    {
        Contracts.Output.OutputStyle.Muted => Muted,
        Contracts.Output.OutputStyle.Accent => Accent,
        Contracts.Output.OutputStyle.Success => Success,
        Contracts.Output.OutputStyle.Warning => Warning,
        Contracts.Output.OutputStyle.Error => Error,
        Contracts.Output.OutputStyle.Heading => Heading,
        _ => Text,
    };
}
