namespace ConsoleForge.Tui;

public sealed record StyledLine(string Text, Style Style = default);

/// <summary>
/// Scrollback with lazy wrapping and a viewport that follows new output until
/// the user scrolls away. Wrapping is cached per width, so idle frames cost
/// almost nothing.
/// </summary>
public sealed class ScrollbackBuffer
{
    private readonly List<StyledLine> _lines = [];
    private List<StyledLine> _wrapped = [];
    private int _wrappedWidth = -1;
    private bool _dirty = true;
    private int _scrollFromBottom;

    public ScrollbackBuffer(int maxLines = 5000)
    {
        MaxLines = Math.Max(100, maxLines);
    }

    public int MaxLines { get; }

    public bool IsAtBottom => _scrollFromBottom == 0;

    public int ScrollFromBottom => _scrollFromBottom;

    public int LogicalLineCount => _lines.Count;

    public void Add(string? text, Style style)
    {
        var normalized = (text ?? string.Empty)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        foreach (var line in normalized.Split('\n'))
        {
            _lines.Add(new StyledLine(line, style));
        }

        if (_lines.Count > MaxLines)
        {
            _lines.RemoveRange(0, _lines.Count - MaxLines);
        }

        if (_scrollFromBottom > 0)
        {
            // Preserve the viewport while output arrives above it.
            _scrollFromBottom++;
        }

        _dirty = true;
    }

    public void Add(StyledLine line) => Add(line.Text, line.Style);

    public void AddRange(IEnumerable<StyledLine> lines)
    {
        foreach (var line in lines)
        {
            Add(line.Text, line.Style);
        }
    }

    public void Clear()
    {
        _lines.Clear();
        _wrapped = [];
        _wrappedWidth = -1;
        _dirty = true;
        _scrollFromBottom = 0;
    }

    /// <summary>Scrolls the viewport; positive values move toward the newest line.</summary>
    public void ScrollBy(int lines)
    {
        _scrollFromBottom = Math.Max(0, _scrollFromBottom - lines);
    }

    public void ScrollToBottom() => _scrollFromBottom = 0;

    /// <summary>Number of wrapped lines currently stored, for the selected width.</summary>
    public int WrappedLineCount(int width) => GetWrapped(Math.Max(1, width)).Count;

    /// <summary>Returns the visible slice, newest at the bottom.</summary>
    public IReadOnlyList<StyledLine> Render(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(0, height);

        var wrapped = GetWrapped(width);
        var maxScroll = Math.Max(0, wrapped.Count - height);
        if (_scrollFromBottom > maxScroll)
        {
            _scrollFromBottom = maxScroll;
        }

        var end = wrapped.Count - _scrollFromBottom;
        var start = Math.Max(0, end - height);

        if (end <= start)
        {
            return [];
        }

        return wrapped.GetRange(start, end - start);
    }

    private List<StyledLine> GetWrapped(int width)
    {
        if (!_dirty && _wrappedWidth == width)
        {
            return _wrapped;
        }

        var wrapped = new List<StyledLine>(_lines.Count);
        foreach (var line in _lines)
        {
            foreach (var segment in TextWrap.Wrap(line.Text, width))
            {
                wrapped.Add(new StyledLine(segment, line.Style));
            }
        }

        _wrapped = wrapped;
        _wrappedWidth = width;
        _dirty = false;
        return _wrapped;
    }
}
