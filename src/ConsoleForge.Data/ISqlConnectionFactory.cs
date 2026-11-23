using Microsoft.Data.SqlClient;

namespace ConsoleForge.Data;

/// <summary>
/// Creates pooled, opened connections. Abstracted so the executor can be tested
/// without a real server and so credential providers (Managed Identity, Key
/// Vault, etc.) can be swapped in without touching repositories.
/// </summary>
public interface ISqlConnectionFactory
{
    Task<SqlConnection> OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>Sanitized description for logs and <c>db check</c>. Never contains secrets.</summary>
    string Describe();
}

public sealed class SqlConnectionFactory : ISqlConnectionFactory
{
    private readonly SqlServerOptions _options;
    private readonly string _connectionString;

    public SqlConnectionFactory(SqlServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _connectionString = BuildConnectionString(options);
    }

    public async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        _options.EnsureConfigured();

        var connection = new SqlConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public string Describe()
    {
        if (!_options.HasConnectionString)
        {
            return "(not configured)";
        }

        var builder = new SqlConnectionStringBuilder(_connectionString);
        var authentication = builder.IntegratedSecurity
            ? "integrated security"
            : string.IsNullOrWhiteSpace(builder.UserID) ? "no user id" : "sql authentication";

        return $"{builder.DataSource}/{builder.InitialCatalog} ({authentication}, encrypt={builder.Encrypt})";
    }

    private static string BuildConnectionString(SqlServerOptions options)
    {
        if (!options.HasConnectionString)
        {
            // Defer the friendly error to first use so the host can start and
            // report "database not configured" instead of crashing on launch.
            return string.Empty;
        }

        var builder = new SqlConnectionStringBuilder(options.ConnectionString!);

        if (!builder.ShouldSerialize("Application Name"))
        {
            builder.ApplicationName = options.ApplicationName;
        }

        if (!builder.ShouldSerialize("Connect Timeout") && options.ConnectTimeoutSeconds > 0)
        {
            builder.ConnectTimeout = options.ConnectTimeoutSeconds;
        }

        return builder.ConnectionString;
    }
}
