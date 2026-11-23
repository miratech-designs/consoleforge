namespace ConsoleForge.Data;

/// <summary>
/// Connection and execution policy. Bound from <c>ConsoleForge:Data</c>, with the
/// connection string taken from <c>ConnectionStrings:ConsoleForge</c>.
/// </summary>
public sealed record SqlServerOptions
{
    public const string SectionName = "ConsoleForge:Data";

    public string? ConnectionString { get; init; }

    /// <summary>Provider selection: <c>SqlServer</c> (default) or <c>InMemory</c> (demo only).</summary>
    public string Provider { get; init; } = "SqlServer";

    public int CommandTimeoutSeconds { get; init; } = 30;

    public int ConnectTimeoutSeconds { get; init; } = 5;

    /// <summary>Retries transient failures. Never used inside a transaction.</summary>
    public bool EnableRetry { get; init; } = true;

    public int MaxRetryAttempts { get; init; } = 3;

    public int RetryBaseDelayMilliseconds { get; init; } = 250;

    public string ApplicationName { get; init; } = "ConsoleForge";

    public bool HasConnectionString => !string.IsNullOrWhiteSpace(ConnectionString);

    public bool IsInMemory => string.Equals(Provider, "InMemory", StringComparison.OrdinalIgnoreCase);

    public void EnsureConfigured()
    {
        if (!HasConnectionString)
        {
            throw new DatabaseUnavailableException(
                "No SQL Server connection string is configured. Set 'ConnectionStrings:ConsoleForge' " +
                "in appsettings.json, a user secret, or the CONSOLEFORGE_ConnectionStrings__ConsoleForge " +
                "environment variable (see docs/data-access.md).");
        }
    }
}
