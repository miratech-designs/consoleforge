using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ConsoleForge.Data;

public static class DataAccessServiceCollectionExtensions
{
    /// <summary>
    /// Registers the ADO.NET data layer. Everything is a singleton because the
    /// driver pools connections; repositories are stateless and thread-safe.
    /// </summary>
    public static IServiceCollection AddSqlServerDataAccess(
        this IServiceCollection services,
        SqlServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton(options);
        services.AddSingleton<ISqlConnectionFactory, SqlConnectionFactory>();
        services.AddSingleton<SqlRetryPolicy>(provider => new SqlRetryPolicy(
            options,
            provider.GetService<ILogger<SqlRetryPolicy>>()));
        services.AddSingleton<IStoredProcedureExecutor, SqlStoredProcedureExecutor>();
        services.AddSingleton<IDatabaseProbe, DatabaseProbe>();
        services.AddSingleton<SqlScriptRunner>();

        return services;
    }
}
