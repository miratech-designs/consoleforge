namespace ConsoleForge.Tui;

/// <summary>
/// Single-line editor with Emacs-style bindings. The shell owns history and
/// completion; this type owns only the text and cursor invariant
/// <c>0 &lt;= Cursor &lt;= Text.Length</c>.
/// </summary>
public sealed class InputLine
{
    public string Text { get; private set; } = string.Empty;

    public int Cursor { get; private set; }

    public bool IsEmpty => Text.Length == 0;

    public void SetText(string? text, int? cursor = null)
    {
        Text = text ?? string.Empty;
        Cursor = Math.Clamp(cursor ?? Text.Length, 0, Text.Length);
    }

    public void Clear() => SetText(string.Empty);

    public void Insert(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        Text = string.Concat(Text.AsSpan(0, Cursor), text, Text.AsSpan(Cursor));
        Cursor += text.Length;
    }

    public void Backspace()
    {
        if (Cursor == 0)
        {
            return;
        }

        Text = Text.Remove(Cursor - 1, 1);
        Cursor--;
    }

    public void DeleteForward()
    {
        if (Cursor >= Text.Length)
        {
            return;
        }

        Text = Text.Remove(Cursor, 1);
    }

    public void DeleteWordBefore()
    {
        if (Cursor == 0)
        {
            return;
        }

        var start = Cursor;
        while (start > 0 && char.IsWhiteSpace(Text[start - 1]))
        {
            start--;
        }

        while (start > 0 && !char.IsWhiteSpace(Text[start - 1]))
        {
            start--;
        }

        Text = Text.Remove(start, Cursor - start);
        Cursor = start;
    }

    public void DeleteToStart()
    {
        Text = Text[Cursor..];
        Cursor = 0;
    }

    public void DeleteToEnd() => Text = Text[..Cursor];

    public void MoveLeft(bool byWord = false)
    {
        if (Cursor == 0)
        {
            return;
        }

        if (!byWord)
        {
            Cursor--;
            return;
        }

        while (Cursor > 0 && char.IsWhiteSpace(Text[Cursor - 1]))
        {
            Cursor--;
        }

        while (Cursor > 0 && !char.IsWhiteSpace(Text[Cursor - 1]))
        {
            Cursor--;
        }
    }

    public void MoveRight(bool byWord = false)
    {
        if (Cursor >= Text.Length)
        {
            return;
        }

        if (!byWord)
        {
            Cursor++;
            return;
        }

        while (Cursor < Text.Length && !char.IsWhiteSpace(Text[Cursor]))
        {
            Cursor++;
        }

        while (Cursor < Text.Length && char.IsWhiteSpace(Text[Cursor]))
        {
            Cursor++;
        }
    }

    public void MoveHome() => Cursor = 0;

    public void MoveEnd() => Cursor = Text.Length;

    /// <summary>
    /// Returns the horizontal window and the cursor position inside it.
    /// One column is reserved for the cursor when the text fills the row.
    /// </summary>
    public (string Text, int CursorOffset) GetView(int width)
    {
        width = Math.Max(1, width);
        if (Text.Length < width)
        {
            return (Text, Cursor);
        }

        var visible = Math.Max(1, width - 1);
        var start = Math.Clamp(Cursor - visible + 1, 0, Text.Length - visible);
        var length = Math.Min(visible, Text.Length - start);
        return (Text.Substring(start, length), Cursor - start);
    }
}
