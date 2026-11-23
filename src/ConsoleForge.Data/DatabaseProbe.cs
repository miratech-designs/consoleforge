namespace ConsoleForge.Data;

/// <summary>
/// Infrastructure procedures that are part of the data layer contract rather
/// than of a business module. Keep this list tiny.
/// </summary>
public static class SystemProcedures
{
    /// <summary>Returns DatabaseName, ServerName, ProductVersion, ServerUtc.</summary>
    public const string Ping = "dbo.usp_System_Ping";
}

public sealed record DatabaseInfo(
    string DatabaseName,
    string ServerName,
    string ProductVersion,
    DateTimeOffset ServerUtc);

public interface IDatabaseProbe
{
    Task<DatabaseInfo> GetInfoAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Connectivity check that goes through a stored procedure, so no SQL text
/// exists anywhere in C#. Throws <see cref="DatabaseUnavailableException"/> when
/// the server cannot be reached.
/// </summary>
public sealed class DatabaseProbe : IDatabaseProbe
{
    private readonly IStoredProcedureExecutor _executor;

    public DatabaseProbe(IStoredProcedureExecutor executor)
    {
        _executor = executor ?? throw new ArgumentNullException(nameof(executor));
    }

    public async Task<DatabaseInfo> GetInfoAsync(CancellationToken cancellationToken = default)
    {
        var result = await _executor
            .QueryAsync(StoredProcedureCall.To(SystemProcedures.Ping), PingMapper.Instance, cancellationToken)
            .ConfigureAwait(false);

        return result.Items.Count > 0
            ? result.Items[0]
            : throw new DataAccessException("System ping returned no rows. Check that db/20_procedures.sql has been applied.");
    }

    private sealed class PingMapper : IRowMapper<DatabaseInfo>
    {
        public static readonly PingMapper Instance = new();

        public DatabaseInfo Map(Microsoft.Data.SqlClient.SqlDataReader reader) =>
            new(
                reader.GetString("DatabaseName"),
                reader.GetString("ServerName"),
                reader.GetString("ProductVersion"),
                new DateTimeOffset(reader.GetUtcDateTime("ServerUtc")));
    }
}
