using ConsoleForge.Contracts.Commands;
using ConsoleForge.Data;

namespace ConsoleForge.App.Commands;

/// <summary>Access to the migration scripts copied next to the executable.</summary>
public sealed class DbScripts
{
    private readonly string _root;

    public DbScripts()
    {
        _root = Path.Combine(AppContext.BaseDirectory, "db");
    }

    public string Root => _root;

    public string Read(string fileName)
    {
        var path = Path.Combine(_root, fileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Database script '{fileName}' was not found under '{_root}'. " +
                "Build the host normally (scripts are copied to the output folder).",
                path);
        }

        return File.ReadAllText(path);
    }
}

public static class DbScriptNames
{
    public const string Schema = "10_schema.sql";
    public const string Procedures = "20_procedures.sql";
    public const string Seed = "30_seed.sql";
}

internal static class DbCommandSupport
{
    public const string DefaultDatabase = "ConsoleForge";

    public static string ResolveDatabaseName(SqlServerOptions options, CommandInvocation invocation)
    {
        var explicitName = invocation.GetOption("database");
        if (!string.IsNullOrWhiteSpace(explicitName))
        {
            return SqlIdentifier.ValidateDatabaseName(explicitName);
        }

        options.EnsureConfigured();
        var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(options.ConnectionString!);
        return string.IsNullOrWhiteSpace(builder.InitialCatalog)
            ? DefaultDatabase
            : SqlIdentifier.ValidateDatabaseName(builder.InitialCatalog);
    }

    public static async Task ApplyScriptAsync(
        SqlScriptRunner runner,
        string connectionString,
        DbScripts scripts,
        string fileName,
        Contracts.Output.IOutput output,
        CancellationToken cancellationToken)
    {
        output.WriteLine($"  applying {fileName}", Contracts.Output.OutputStyle.Muted);
        var batches = await runner.ExecuteAsync(
            connectionString,
            scripts.Read(fileName),
            progress: null,
            cancellationToken);

        output.WriteLine($"    {batches} batch(es) ok", Contracts.Output.OutputStyle.Muted);
    }
}

public sealed class DbCheckCommand : ICommand
{
    private readonly IDatabaseProbe _probe;
    private readonly ISqlConnectionFactory _factory;
    private readonly SqlServerOptions _options;

    public DbCheckCommand(IDatabaseProbe probe, ISqlConnectionFactory factory, SqlServerOptions options)
    {
        _probe = probe;
        _factory = factory;
        _options = options;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "db check",
        Summary = "Verify connectivity by calling dbo.usp_System_Ping.",
        Examples = ["consoleforge db check", "consoleforge --connection \"Server=...;Database=...\" db check"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (_options.IsInMemory)
        {
            context.Output.WriteWarning("Data provider is 'InMemory'; no SQL Server connection is used.");
            return CommandResult.Ok("In-memory provider active.");
        }

        if (!_options.HasConnectionString)
        {
            return CommandResult.Unavailable(
                "No connection string configured. Set ConnectionStrings:ConsoleForge, or pass --connection.");
        }

        context.Output.WriteLine($"Connection: {_factory.Describe()}", Contracts.Output.OutputStyle.Muted);

        try
        {
            var info = await _probe.GetInfoAsync(cancellationToken);
            var rows = new List<IReadOnlyList<string>>
            {
                new[] { "Database", info.DatabaseName },
                new[] { "Server", info.ServerName },
                new[] { "Version", Summarize(info.ProductVersion) },
                new[] { "Server time (UTC)", info.ServerUtc.ToString("u") },
            };

            context.Output.WriteTable(TableOf(rows));
            context.Output.WriteSuccess("Database reachable.");
            return CommandResult.Ok();
        }
        catch (DataAccessException exception)
        {
            context.Output.WriteError(exception.Message);
            context.Output.WriteLine(
                "Hint: run 'db init' to create the database and apply scripts, or check the connection string.",
                Contracts.Output.OutputStyle.Muted);

            return CommandResult.Unavailable(exception.Message);
        }
    }

    private static Contracts.Output.Table TableOf(IReadOnlyList<IReadOnlyList<string>> rows) =>
        Contracts.Output.Table.Of("Database", ["Property", "Value"], rows);

    private static string Summarize(string version)
    {
        var firstLine = version.Replace("\r", string.Empty, StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? version;

        return firstLine.Length <= 110 ? firstLine : firstLine[..107] + "...";
    }
}

public sealed class DbInitCommand : ICommand
{
    private readonly SqlServerOptions _options;
    private readonly SqlServerDatabaseAdmin _admin;
    private readonly SqlScriptRunner _runner;
    private readonly DbScripts _scripts;

    public DbInitCommand(
        SqlServerOptions options,
        SqlServerDatabaseAdmin admin,
        SqlScriptRunner runner,
        DbScripts scripts)
    {
        _options = options;
        _admin = admin;
        _runner = runner;
        _scripts = scripts;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "db init",
        Summary = "Create the database if needed, then apply schema, procedures and seed data.",
        Options =
        [
            new CommandOption("database", null, "Target database name (default: connection's Initial Catalog).", RequiresValue: true),
            new CommandOption("no-seed", null, "Skip sample data."),
        ],
        Examples = ["consoleforge db init", "consoleforge db init --database ConsoleForge_Dev"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        _options.EnsureConfigured();
        var database = DbCommandSupport.ResolveDatabaseName(_options, invocation);

        context.Output.WriteLine($"Target database: {database}", Contracts.Output.OutputStyle.Accent);

        if (!await _admin.ExistsAsync(database, cancellationToken))
        {
            context.Output.WriteLine($"  creating database {database}", Contracts.Output.OutputStyle.Muted);
            await _admin.CreateAsync(database, cancellationToken);
        }
        else
        {
            context.Output.WriteLine("  database already exists", Contracts.Output.OutputStyle.Muted);
        }

        var connectionString = _admin.BuildConnectionString(database);
        await DbCommandSupport.ApplyScriptAsync(_runner, connectionString, _scripts, DbScriptNames.Schema, context.Output, cancellationToken);
        await DbCommandSupport.ApplyScriptAsync(_runner, connectionString, _scripts, DbScriptNames.Procedures, context.Output, cancellationToken);

        if (!invocation.GetFlag("no-seed"))
        {
            await DbCommandSupport.ApplyScriptAsync(_runner, connectionString, _scripts, DbScriptNames.Seed, context.Output, cancellationToken);
        }

        context.Output.WriteSuccess($"Database '{database}' is ready.");
        return CommandResult.Ok();
    }
}

public sealed class DbProcsCommand : ICommand
{
    private readonly SqlServerOptions _options;
    private readonly SqlServerDatabaseAdmin _admin;
    private readonly SqlScriptRunner _runner;
    private readonly DbScripts _scripts;

    public DbProcsCommand(
        SqlServerOptions options,
        SqlServerDatabaseAdmin admin,
        SqlScriptRunner runner,
        DbScripts scripts)
    {
        _options = options;
        _admin = admin;
        _runner = runner;
        _scripts = scripts;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "db procs",
        Summary = "Apply only the stored-procedure script (idempotent).",
        Options = [new CommandOption("database", null, "Target database name.", RequiresValue: true)],
        Examples = ["consoleforge db procs"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        _options.EnsureConfigured();
        var database = DbCommandSupport.ResolveDatabaseName(_options, invocation);
        var connectionString = _admin.BuildConnectionString(database);

        await DbCommandSupport.ApplyScriptAsync(_runner, connectionString, _scripts, DbScriptNames.Procedures, context.Output, cancellationToken);
        context.Output.WriteSuccess("Stored procedures applied.");
        return CommandResult.Ok();
    }
}

public sealed class DbSeedCommand : ICommand
{
    private readonly SqlServerOptions _options;
    private readonly SqlServerDatabaseAdmin _admin;
    private readonly SqlScriptRunner _runner;
    private readonly DbScripts _scripts;

    public DbSeedCommand(
        SqlServerOptions options,
        SqlServerDatabaseAdmin admin,
        SqlScriptRunner runner,
        DbScripts scripts)
    {
        _options = options;
        _admin = admin;
        _runner = runner;
        _scripts = scripts;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "db seed",
        Summary = "Apply the idempotent sample-data script.",
        Options = [new CommandOption("database", null, "Target database name.", RequiresValue: true)],
        Examples = ["consoleforge db seed"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        _options.EnsureConfigured();
        var database = DbCommandSupport.ResolveDatabaseName(_options, invocation);
        var connectionString = _admin.BuildConnectionString(database);

        await DbCommandSupport.ApplyScriptAsync(_runner, connectionString, _scripts, DbScriptNames.Seed, context.Output, cancellationToken);
        context.Output.WriteSuccess("Seed data applied.");
        return CommandResult.Ok();
    }
}

public sealed class DbResetCommand : ICommand
{
    private readonly SqlServerOptions _options;
    private readonly SqlServerDatabaseAdmin _admin;
    private readonly SqlScriptRunner _runner;
    private readonly DbScripts _scripts;

    public DbResetCommand(
        SqlServerOptions options,
        SqlServerDatabaseAdmin admin,
        SqlScriptRunner runner,
        DbScripts scripts)
    {
        _options = options;
        _admin = admin;
        _runner = runner;
        _scripts = scripts;
    }

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "db reset",
        Summary = "Drop and recreate the database (destructive).",
        Options =
        [
            new CommandOption("database", null, "Target database name.", RequiresValue: true),
            new CommandOption("yes", "y", "Confirm the destructive operation."),
        ],
        Examples = ["consoleforge db reset --yes"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        if (!invocation.GetFlag("yes"))
        {
            return CommandResult.Usage("Refusing to drop a database without --yes.");
        }

        _options.EnsureConfigured();
        var database = DbCommandSupport.ResolveDatabaseName(_options, invocation);

        if (string.Equals(database, "master", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(database, "model", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(database, "msdb", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(database, "tempdb", StringComparison.OrdinalIgnoreCase))
        {
            return CommandResult.Usage($"Refusing to drop system database '{database}'.");
        }

        context.Output.WriteLine($"Dropping database {database}", Contracts.Output.OutputStyle.Warning);
        await _admin.DropAsync(database, force: true, cancellationToken);
        await _admin.CreateAsync(database, cancellationToken);

        var connectionString = _admin.BuildConnectionString(database);
        await DbCommandSupport.ApplyScriptAsync(_runner, connectionString, _scripts, DbScriptNames.Schema, context.Output, cancellationToken);
        await DbCommandSupport.ApplyScriptAsync(_runner, connectionString, _scripts, DbScriptNames.Procedures, context.Output, cancellationToken);
        await DbCommandSupport.ApplyScriptAsync(_runner, connectionString, _scripts, DbScriptNames.Seed, context.Output, cancellationToken);

        context.Output.WriteSuccess($"Database '{database}' recreated.");
        return CommandResult.Ok();
    }
}
