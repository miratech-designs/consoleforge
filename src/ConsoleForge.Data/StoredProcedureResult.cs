namespace ConsoleForge.Data;

/// <summary>Metadata returned by every stored-procedure call.</summary>
public class StoredProcedureResult
{
    public int RecordsAffected { get; init; }

    public int? ReturnValue { get; init; }

    /// <summary>Output parameters keyed by name without the leading <c>@</c>.</summary>
    public IReadOnlyDictionary<string, object?> OutputParameters { get; init; } =
        new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

    /// <summary>PRINT/RAISERROR informational messages emitted by the procedure.</summary>
    public IReadOnlyList<string> Messages { get; init; } = [];

    public TimeSpan Elapsed { get; init; }

    public object? GetOutput(string name) =>
        OutputParameters.TryGetValue(name, out var value) ? value : null;

    public int GetRequiredInt(string name)
    {
        var value = GetOutput(name);
        if (value is null or DBNull)
        {
            throw new DataAccessException($"Stored procedure did not return the required output parameter '@{name}'.");
        }

        return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    public string? GetOutputString(string name) => GetOutput(name) as string;
}

/// <summary>A query result plus call metadata.</summary>
public sealed class StoredProcedureResult<T> : StoredProcedureResult
{
    public IReadOnlyList<T> Items { get; init; } = [];

    public T? FirstOrDefault() => Items.Count == 0 ? default : Items[0];
}
