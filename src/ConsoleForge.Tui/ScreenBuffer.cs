namespace ConsoleForge.Tui;

public readonly record struct Rect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    public Rect Inset(int left, int top, int right, int bottom) =>
        new(X + left, Y + top, Math.Max(0, Width - left - right), Math.Max(0, Height - top - bottom));
}

/// <summary>One character cell: glyph plus color/attribute style.</summary>
public struct Cell : IEquatable<Cell>
{
    public Cell(char character, Style style)
    {
        Character = character;
        Style = style;
    }

    public char Character { get; set; }

    public Style Style { get; set; }

    public bool Equals(Cell other) => Character == other.Character && Style.Equals(other.Style);

    public override bool Equals(object? obj) => obj is Cell cell && Equals(cell);

    public override int GetHashCode() => HashCode.Combine(Character, Style);

    public static bool operator ==(Cell left, Cell right) => left.Equals(right);

    public static bool operator !=(Cell left, Cell right) => !left.Equals(right);
}

/// <summary>
/// Double buffer used for flicker-free drawing. Views draw a complete frame;
/// <see cref="Terminal"/> emits only the cells that changed.
/// </summary>
public sealed class ScreenBuffer
{
    private Cell[] _cells;

    public ScreenBuffer(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _cells = CreateEmptyCells(Width * Height);
    }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public ReadOnlySpan<Cell> Cells => _cells;

    public void Resize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == Width && height == Height)
        {
            return;
        }

        Width = width;
        Height = height;
        _cells = CreateEmptyCells(width * height);
    }

    public void Clear(Style style)
    {
        var cell = new Cell(' ', style);
        Array.Fill(_cells, cell);
    }

    public Cell Get(int x, int y)
    {
        if (!InBounds(x, y))
        {
            return default;
        }

        return _cells[(y * Width) + x];
    }

    public void Set(int x, int y, char character, Style style)
    {
        if (!InBounds(x, y))
        {
            return;
        }

        _cells[(y * Width) + x] = new Cell(Sanitize(character), style);
    }

    public void Write(int x, int y, string? text, Style style, int maxWidth = int.MaxValue)
    {
        if (string.IsNullOrEmpty(text) || maxWidth <= 0)
        {
            return;
        }

        var limit = Math.Min(maxWidth, Width - x);
        var written = 0;
        foreach (var character in text)
        {
            if (written >= limit)
            {
                break;
            }

            Set(x + written, y, character, style);
            written++;
        }
    }

    public void Fill(Rect rect, char character, Style style)
    {
        var cell = new Cell(Sanitize(character), style);
        var left = Math.Max(0, rect.X);
        var top = Math.Max(0, rect.Y);
        var right = Math.Min(Width, rect.Right);
        var bottom = Math.Min(Height, rect.Bottom);

        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                _cells[(y * Width) + x] = cell;
            }
        }
    }

    /// <summary>Draws a one-line border box with an optional title.</summary>
    public void DrawBox(
        Rect rect,
        TuiGlyphs glyphs,
        Style borderStyle,
        Style fillStyle,
        string? title = null,
        Style? titleStyle = null)
    {
        if (rect.Width < 2 || rect.Height < 2)
        {
            return;
        }

        Fill(rect, ' ', fillStyle);

        var right = rect.Right - 1;
        var bottom = rect.Bottom - 1;

        for (var x = rect.X + 1; x < right; x++)
        {
            Set(x, rect.Y, glyphs.Horizontal[0], borderStyle);
            Set(x, bottom, glyphs.Horizontal[0], borderStyle);
        }

        for (var y = rect.Y + 1; y < bottom; y++)
        {
            Set(rect.X, y, glyphs.Vertical[0], borderStyle);
            Set(right, y, glyphs.Vertical[0], borderStyle);
        }

        Set(rect.X, rect.Y, glyphs.TopLeft[0], borderStyle);
        Set(right, rect.Y, glyphs.TopRight[0], borderStyle);
        Set(rect.X, bottom, glyphs.BottomLeft[0], borderStyle);
        Set(right, bottom, glyphs.BottomRight[0], borderStyle);

        if (!string.IsNullOrWhiteSpace(title) && rect.Width > 4)
        {
            var maxTitle = rect.Width - 4;
            var clipped = TextWrap.Truncate(title, maxTitle, glyphs.Ellipsis);
            Write(rect.X + 2, rect.Y, " " + clipped + " ", titleStyle ?? borderStyle);
        }
    }

    public void DrawHorizontalRule(int x, int y, int width, TuiGlyphs glyphs, Style style)
    {
        for (var i = 0; i < width; i++)
        {
            Set(x + i, y, glyphs.Horizontal[0], style);
        }
    }

    private static Cell[] CreateEmptyCells(int count)
    {
        var cells = new Cell[count];
        Array.Fill(cells, new Cell(' ', Style.Default));
        return cells;
    }

    private bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    private static char Sanitize(char character) =>
        character is '\t' ? ' ' : char.IsControl(character) ? ' ' : character;
}
