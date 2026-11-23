using System.Text;

using ConsoleForge.Contracts.Output;

namespace ConsoleForge.Tui;

/// <summary>
/// Renders <see cref="Table"/> as box-drawing lines. Columns shrink to fit the
/// available width; content is truncated with an ellipsis, never wrapped, so
/// tabular output stays readable.
/// </summary>
public static class TableRenderer
{
    public static IReadOnlyList<StyledLine> Render(Table table, TuiTheme theme, int maxWidth) =>
        Render(table, theme, maxWidth, theme.Glyphs);

    /// <summary>Plain, colorless output for CLI mode and logs.</summary>
    public static IReadOnlyList<StyledLine> RenderPlain(Table table, int maxWidth) =>
        Render(table, TuiTheme.Mono, maxWidth, TuiGlyphs.Ascii);

    private static IReadOnlyList<StyledLine> Render(
        Table table,
        TuiTheme theme,
        int maxWidth,
        TuiGlyphs glyphs)
    {
        if (table.Columns.Count == 0)
        {
            return [];
        }

        var columns = table.Columns;
        var widths = ComputeWidths(table, Math.Max(1, maxWidth));
        var alignments = columns.Select(column => column.Alignment).ToArray();
        var lineStyle = theme.IsMonochrome ? Style.Default : theme.Text;
        var borderStyle = theme.IsMonochrome ? Style.Default : theme.Border;

        var lines = new List<StyledLine>();

        if (!string.IsNullOrWhiteSpace(table.Title))
        {
            lines.Add(new StyledLine(table.Title!, theme.Heading));
        }

        lines.Add(new StyledLine(
            BuildRule(glyphs.TopLeft, glyphs.Cross, glyphs.TopRight, widths, glyphs),
            borderStyle));

        lines.Add(new StyledLine(
            BuildRow(columns.Select(column => column.Header).ToArray(), widths, alignments, glyphs),
            theme.Heading));

        lines.Add(new StyledLine(
            BuildRule(glyphs.TeeLeft, glyphs.Cross, glyphs.TeeRight, widths, glyphs),
            borderStyle));

        foreach (var row in table.Rows)
        {
            lines.Add(new StyledLine(
                BuildRow(row, widths, alignments, glyphs),
                lineStyle));
        }

        lines.Add(new StyledLine(
            BuildRule(glyphs.BottomLeft, glyphs.Cross, glyphs.BottomRight, widths, glyphs),
            borderStyle));

        return lines;
    }

    /// <summary>Column widths excluding padding and borders.</summary>
    public static int[] ComputeWidths(Table table, int maxWidth)
    {
        var count = table.Columns.Count;
        var widths = new int[count];

        for (var index = 0; index < count; index++)
        {
            widths[index] = Math.Max(1, table.Columns[index].Header.Length);
        }

        foreach (var row in table.Rows)
        {
            for (var index = 0; index < count; index++)
            {
                var value = index < row.Count ? row[index] ?? string.Empty : string.Empty;
                widths[index] = Math.Max(widths[index], Math.Min(value.Length, 60));
            }
        }

        var available = maxWidth - ((3 * count) + 1);
        if (available < count)
        {
            available = count;
        }

        while (widths.Sum() > available)
        {
            var widest = 0;
            for (var index = 1; index < count; index++)
            {
                if (widths[index] > widths[widest])
                {
                    widest = index;
                }
            }

            if (widths[widest] <= 3)
            {
                break;
            }

            widths[widest]--;
        }

        return widths;
    }

    private static string BuildRule(
        string left,
        string middle,
        string right,
        IReadOnlyList<int> widths,
        TuiGlyphs glyphs)
    {
        var builder = new StringBuilder();
        builder.Append(left);

        for (var index = 0; index < widths.Count; index++)
        {
            builder.Append(glyphs.Horizontal[0], widths[index] + 2);
            if (index < widths.Count - 1)
            {
                builder.Append(middle);
            }
        }

        builder.Append(right);
        return builder.ToString();
    }

    private static string BuildRow(
        IReadOnlyList<string> values,
        IReadOnlyList<int> widths,
        IReadOnlyList<ColumnAlignment> alignments,
        TuiGlyphs glyphs)
    {
        var builder = new StringBuilder();
        builder.Append(glyphs.Vertical[0]);

        for (var index = 0; index < widths.Count; index++)
        {
            var value = index < values.Count ? values[index] ?? string.Empty : string.Empty;
            builder.Append(' ');
            builder.Append(Format(value, widths[index], alignments[index], glyphs));
            builder.Append(' ');
            builder.Append(glyphs.Vertical[0]);
        }

        return builder.ToString();
    }

    private static string Format(string value, int width, ColumnAlignment alignment, TuiGlyphs glyphs)
    {
        var text = TextWrap.Truncate(value, width, glyphs.Ellipsis);
        var padding = Math.Max(0, width - text.Length);

        return alignment switch
        {
            ColumnAlignment.Right => new string(' ', padding) + text,
            ColumnAlignment.Center => new string(' ', padding / 2) + text + new string(' ', padding - (padding / 2)),
            _ => text + new string(' ', padding),
        };
    }
}
