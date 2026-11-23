namespace ConsoleForge.Tui;

public sealed record StatusSegment(string Text, Style? Style = null);

/// <summary>Single-line status bar: left context, right key hints.</summary>
public static class StatusBarRenderer
{
    public static void Draw(
        ScreenBuffer buffer,
        int y,
        IReadOnlyList<StatusSegment> left,
        IReadOnlyList<StatusSegment> right,
        Style barStyle,
        Style fallbackStyle)
    {
        if (y < 0 || y >= buffer.Height)
        {
            return;
        }

        buffer.Fill(new Rect(0, y, buffer.Width, 1), ' ', barStyle);

        var leftWidth = Measure(left);
        var rightWidth = Measure(right);
        var x = 1;

        if (leftWidth + rightWidth + 2 > buffer.Width)
        {
            // Drop the right-hand hints first; they are the least critical.
            right = [];
        }

        foreach (var segment in left)
        {
            if (x >= buffer.Width - 1)
            {
                break;
            }

            var available = buffer.Width - x - 1;
            var text = TextWrap.Truncate(segment.Text, available, "…");
            buffer.Write(x, y, text, segment.Style ?? fallbackStyle);
            x += text.Length + 2;
        }

        if (right.Count > 0)
        {
            var start = Math.Max(x, buffer.Width - rightWidth - 1);
            var cursor = start;
            foreach (var segment in right)
            {
                if (cursor >= buffer.Width)
                {
                    break;
                }

                var available = buffer.Width - cursor - 1;
                var text = TextWrap.Truncate(segment.Text, available, "…");
                buffer.Write(cursor, y, text, segment.Style ?? fallbackStyle);
                cursor += text.Length + 2;
            }
        }
    }

    private static int Measure(IReadOnlyList<StatusSegment> segments) =>
        segments.Count == 0 ? 0 : segments.Sum(segment => segment.Text.Length) + (2 * (segments.Count - 1));
}
