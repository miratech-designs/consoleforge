namespace ConsoleForge.Contracts.Output;

public enum ColumnAlignment
{
    Left,
    Center,
    Right,
}

public sealed record TableColumn(string Header, ColumnAlignment Alignment = ColumnAlignment.Left);

/// <summary>
/// Host-neutral tabular data. The TUI renders box-drawing tables, CLI mode
/// renders aligned plain text, and both derive from this single structure.
/// </summary>
public sealed class Table
{
    public Table(
        string? title,
        IReadOnlyList<TableColumn> columns,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);

        Title = title;
        Columns = columns;
        Rows = rows;
    }

    public string? Title { get; }

    public IReadOnlyList<TableColumn> Columns { get; }

    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }

    /// <summary>
    /// Convenience factory: <c>Table.Of("Customers", ["Id", "Name"], rows)</c>.
    /// </summary>
    public static Table Of(
        string? title,
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyList<ColumnAlignment>? alignments = null)
    {
        if (alignments is not null && alignments.Count != headers.Count)
        {
            throw new ArgumentException("Alignment count must match the header count.", nameof(alignments));
        }

        var columns = headers
            .Select((header, index) => new TableColumn(
                header,
                alignments is null ? ColumnAlignment.Left : alignments[index]))
            .ToArray();

        return new Table(title, columns, rows);
    }

    public static Table Empty(string message) =>
        new(null, [new TableColumn("Result")], [[message]]);
}
