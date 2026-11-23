using System.Globalization;
using System.Text;

namespace ConsoleForge.Tui;

/// <summary>How much color the terminal can render.</summary>
public enum ColorMode
{
    None,
    Ansi16,
    Ansi256,
    TrueColor,
}

[Flags]
public enum TextStyle
{
    None = 0,
    Bold = 1,
    Dim = 2,
    Italic = 4,
    Underline = 8,
    Reverse = 16,
}

/// <summary>24-bit color. Conversion to 256/16 colors happens at render time.</summary>
public readonly record struct Color(byte R, byte G, byte B)
{
    public static Color Rgb(byte r, byte g, byte b) => new(r, g, b);

    public static Color FromHex(string hex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hex);
        var span = hex.AsSpan().TrimStart('#');
        if (span.Length != 6)
        {
            throw new FormatException($"'{hex}' is not a #RRGGBB color.");
        }

        return new Color(
            byte.Parse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(span[4..], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }

    public string ToHex() => $"#{R:x2}{G:x2}{B:x2}";
}

/// <summary>Foreground, background and text attributes for one cell.</summary>
public readonly record struct Style(Color? Foreground, Color? Background, TextStyle Text = TextStyle.None)
{
    public static readonly Style Default;

    public static Style Fg(Color color) => new(color, null);

    public static Style Bg(Color color) => new(null, color);

    public Style WithForeground(Color? color) => this with { Foreground = color };

    public Style WithBackground(Color? color) => this with { Background = color };

    public Style Add(TextStyle attributes) => this with { Text = Text | attributes };

    /// <summary>Builds the SGR sequence for this style (without the leading ESC).</summary>
    public void AppendSgr(StringBuilder builder, ColorMode mode)
    {
        if (mode == ColorMode.None)
        {
            return;
        }

        builder.Append("\u001b[0");

        if (Foreground is { } foreground)
        {
            AppendColor(builder, foreground, mode, background: false);
        }

        if (Background is { } background)
        {
            AppendColor(builder, background, mode, background: true);
        }

        if (Text.HasFlag(TextStyle.Bold))
        {
            builder.Append(";1");
        }

        if (Text.HasFlag(TextStyle.Dim))
        {
            builder.Append(";2");
        }

        if (Text.HasFlag(TextStyle.Italic))
        {
            builder.Append(";3");
        }

        if (Text.HasFlag(TextStyle.Underline))
        {
            builder.Append(";4");
        }

        if (Text.HasFlag(TextStyle.Reverse))
        {
            builder.Append(";7");
        }

        builder.Append('m');
    }

    private static void AppendColor(StringBuilder builder, Color color, ColorMode mode, bool background)
    {
        var prefix = background ? "48" : "38";

        switch (mode)
        {
            case ColorMode.TrueColor:
                builder.Append(CultureInfo.InvariantCulture, $";{prefix};2;{color.R};{color.G};{color.B}");
                break;
            case ColorMode.Ansi256:
                builder.Append(CultureInfo.InvariantCulture, $";{prefix};5;{ToAnsi256(color)}");
                break;
            case ColorMode.Ansi16:
                builder.Append(CultureInfo.InvariantCulture, $";{(background ? 40 : 30) + ToAnsi16(color)}");
                break;
            default:
                break;
        }
    }

    public static byte ToAnsi256(Color color)
    {
        // Map to the 6x6x6 color cube (indices 16..231).
        static int Level(byte value) => (int)Math.Round(value / 255.0 * 5, MidpointRounding.AwayFromZero);
        return (byte)(16 + (36 * Level(color.R)) + (6 * Level(color.G)) + Level(color.B));
    }

    public static byte ToAnsi16(Color color)
    {
        var bright = color.R + color.G + color.B > 382 ? 8 : 0;
        var red = color.R > 127 ? 1 : 0;
        var green = color.G > 127 ? 2 : 0;
        var blue = color.B > 127 ? 4 : 0;
        return (byte)(bright + red + green + blue);
    }
}

/// <summary>
/// Named palette for the default dark theme. Keeping colors in one place makes
/// theming (and a future "light" theme) a data change, not a code change.
/// </summary>
public static class Palette
{
    public static readonly Color Background = Color.FromHex("#0E1117");
    public static readonly Color Panel = Color.FromHex("#161B24");
    public static readonly Color Border = Color.FromHex("#2B313D");
    public static readonly Color Text = Color.FromHex("#D7DCE5");
    public static readonly Color Muted = Color.FromHex("#8A94A6");
    public static readonly Color Accent = Color.FromHex("#5CC8FF");
    public static readonly Color AccentDim = Color.FromHex("#2B6E8F");
    public static readonly Color Success = Color.FromHex("#7EE787");
    public static readonly Color Warning = Color.FromHex("#F2CC60");
    public static readonly Color Error = Color.FromHex("#FF7B72");
    public static readonly Color Header = Color.FromHex("#1B2432");
    public static readonly Color Selection = Color.FromHex("#243043");
    public static readonly Color Black = Color.FromHex("#000000");
    public static readonly Color White = Color.FromHex("#FFFFFF");
}
