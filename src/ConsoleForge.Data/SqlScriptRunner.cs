using Microsoft.Data.SqlClient;

namespace ConsoleForge.Data;

/// <summary>
/// Executes migration scripts (files containing GO-separated batches). Used by
/// the <c>db</c> commands in this proof of concept and by deployment tooling.
/// In production, prefer a dedicated migration runner (DbUp, Flyway, SSDT or
/// your DBA's pipeline) and keep this for local bootstrap.
/// </summary>
public sealed class SqlScriptRunner
{
    private readonly SqlServerOptions _options;

    public SqlScriptRunner(SqlServerOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task<int> ExecuteAsync(
        string connectionString,
        string script,
        Action<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentNullException.ThrowIfNull(script);

        var batches = SqlBatchSplitter.Split(script);
        if (batches.Count == 0)
        {
            return 0;
        }

        try
        {
            await using var connection = new SqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            var executed = 0;
            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Invoke($"batch {executed + 1}/{batches.Count}");

                await using var command = connection.CreateCommand();
                command.CommandText = batch;
                command.CommandTimeout = Math.Max(120, _options.CommandTimeoutSeconds);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                executed++;
            }

            return executed;
        }
        catch (SqlException exception)
        {
            throw SqlServerExceptionTranslator.Translate(exception);
        }
    }
}

/// <summary>Splits T-SQL scripts on lines that contain only <c>GO</c> (batch separator).</summary>
public static class SqlBatchSplitter
{
    public static IReadOnlyList<string> Split(string script)
    {
        ArgumentNullException.ThrowIfNull(script);

        var batches = new List<string>();
        var current = new System.Text.StringBuilder();

        foreach (var line in script.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (IsBatchSeparator(line))
            {
                AddBatch(batches, current);
                continue;
            }

            current.AppendLine(line);
        }

        AddBatch(batches, current);
        return batches;
    }

    private static bool IsBatchSeparator(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Equals("GO", StringComparison.OrdinalIgnoreCase) ||
               trimmed.Equals("GO;", StringComparison.OrdinalIgnoreCase);
    }

    private static void AddBatch(List<string> batches, System.Text.StringBuilder current)
    {
        var text = current.ToString().Trim();
        current.Clear();
        if (text.Length > 0)
        {
            batches.Add(text);
        }
    }
}
