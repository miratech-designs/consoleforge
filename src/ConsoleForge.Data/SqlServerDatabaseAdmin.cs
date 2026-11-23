using Microsoft.Data.SqlClient;

namespace ConsoleForge.Data;

/// <summary>
/// Database-level administrative operations used only by bootstrap commands.
///
/// This is the one intentional exception to "no SQL text in C#": CREATE/DROP
/// DATABASE and DB_ID cannot be parameterized or wrapped in a stored procedure
/// that lives inside the database being created. Identifiers are validated and
/// quoted; no user-supplied fragment is ever concatenated. Business data access
/// must still go through stored procedures.
/// </summary>
public sealed class SqlServerDatabaseAdmin
{
    private readonly SqlServerOptions _options;

    public SqlServerDatabaseAdmin(SqlServerOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public async Task<bool> ExistsAsync(string database, CancellationToken cancellationToken = default)
    {
        var name = SqlIdentifier.ValidateDatabaseName(database);
        try
        {
            await using var connection = new SqlConnection(BuildMasterConnectionString());
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT DB_ID(@name)";
            command.Parameters.AddWithValue("@name", name);
            var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return result is not null and not DBNull;
        }
        catch (SqlException exception)
        {
            throw SqlServerExceptionTranslator.Translate(exception);
        }
    }

    public async Task CreateAsync(string database, CancellationToken cancellationToken = default)
    {
        var name = SqlIdentifier.ValidateDatabaseName(database);
        try
        {
            await using var connection = new SqlConnection(BuildMasterConnectionString());
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            await using var command = connection.CreateCommand();
            command.CommandText = $"CREATE DATABASE {SqlIdentifier.Quote(name)}";
            command.CommandTimeout = 180;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException exception)
        {
            throw SqlServerExceptionTranslator.Translate(exception);
        }
    }

    public async Task DropAsync(
        string database,
        bool force,
        CancellationToken cancellationToken = default)
    {
        var name = SqlIdentifier.ValidateDatabaseName(database);
        var quoted = SqlIdentifier.Quote(name);

        try
        {
            await using var connection = new SqlConnection(BuildMasterConnectionString());
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            if (force)
            {
                await using var singleUser = connection.CreateCommand();
                singleUser.CommandText = $"ALTER DATABASE {quoted} SET SINGLE_USER WITH ROLLBACK IMMEDIATE";
                singleUser.CommandTimeout = 120;
                await singleUser.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using var drop = connection.CreateCommand();
            drop.CommandText = $"DROP DATABASE {quoted}";
            drop.CommandTimeout = 180;
            await drop.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException exception)
        {
            throw SqlServerExceptionTranslator.Translate(exception);
        }
    }

    public string BuildMasterConnectionString()
    {
        _options.EnsureConfigured();
        var builder = new SqlConnectionStringBuilder(_options.ConnectionString!)
        {
            InitialCatalog = "master",
        };

        if (!builder.ShouldSerialize("Application Name"))
        {
            builder.ApplicationName = _options.ApplicationName + "-admin";
        }

        return builder.ConnectionString;
    }

    public string BuildConnectionString(string database)
    {
        _options.EnsureConfigured();
        var builder = new SqlConnectionStringBuilder(_options.ConnectionString!)
        {
            InitialCatalog = SqlIdentifier.ValidateDatabaseName(database),
        };

        return builder.ConnectionString;
    }
}
