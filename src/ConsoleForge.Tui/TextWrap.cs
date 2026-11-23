namespace ConsoleForge.Tui;

/// <summary>
/// Word wrapping for plain text. One display column per character, which is
/// exactly right for ASCII and box drawing. Wide (CJK) and combining characters
/// need a Unicode-width table; see docs/tui.md for the extension point.
/// </summary>
public static class TextWrap
{
    public static IReadOnlyList<string> Wrap(string? text, int width)
    {
        width = Math.Max(1, width);

        if (string.IsNullOrEmpty(text))
        {
            return [string.Empty];
        }

        var lines = new List<string>();
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        foreach (var rawLine in normalized.Split('\n'))
        {
            var line = ExpandTabs(rawLine).TrimEnd();

            while (line.Length > width)
            {
                var candidate = line.LastIndexOf(' ', Math.Min(width, line.Length - 1));
                var breakAt = candidate > 0 ? candidate : width;
                lines.Add(line[..breakAt].TrimEnd());
                line = line[breakAt..].TrimStart();
            }

            lines.Add(line);
        }

        return lines;
    }

    public static string Truncate(string? text, int width, string ellipsis = "…")
    {
        if (string.IsNullOrEmpty(text) || width <= 0)
        {
            return string.Empty;
        }

        if (text.Length <= width)
        {
            return text;
        }

        if (width <= ellipsis.Length)
        {
            return text[..width];
        }

        return string.Concat(text.AsSpan(0, width - ellipsis.Length), ellipsis);
    }

    /// <summary>Pads or truncates to an exact cell width.</summary>
    public static string Fit(string? text, int width, string ellipsis = "…")
    {
        var clipped = Truncate(text, width, ellipsis);
        return clipped.Length == width ? clipped : clipped.PadRight(width);
    }

    public static string ExpandTabs(string text, int tabWidth = 4)
    {
        if (!text.Contains('\t'))
        {
            return text;
        }

        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var character in text)
        {
            builder.Append(character == '\t' ? new string(' ', tabWidth) : character);
        }

        return builder.ToString();
    }
}
