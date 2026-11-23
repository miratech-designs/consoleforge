using System.Diagnostics;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace ConsoleForge.Data;

/// <summary>
/// Exponential backoff with jitter for transient SQL Server failures.
/// The policy is intentionally small and explicit; swap in Polly if the retry
/// surface grows (circuit breakers, bulkheads, ...).
/// </summary>
public sealed class SqlRetryPolicy
{
    private readonly SqlServerOptions _options;
    private readonly ILogger<SqlRetryPolicy>? _logger;

    public SqlRetryPolicy(SqlServerOptions options, ILogger<SqlRetryPolicy>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _logger = logger;
    }

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);

        var maxAttempts = _options.EnableRetry ? Math.Max(1, _options.MaxRetryAttempts) : 1;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await operation(cancellationToken).ConfigureAwait(false);
            }
            catch (SqlException exception) when (
                attempt < maxAttempts &&
                SqlServerErrors.IsTransient(exception) &&
                !cancellationToken.IsCancellationRequested)
            {
                var delay = CalculateDelay(attempt);
                _logger?.LogWarning(
                    "Transient SQL failure {Number} on attempt {Attempt}/{MaxAttempts}; retrying in {Delay} ms.",
                    exception.Number,
                    attempt,
                    maxAttempts,
                    (int)delay.TotalMilliseconds);

                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public static bool IsTransient(Exception exception, CancellationToken cancellationToken = default) =>
        !cancellationToken.IsCancellationRequested &&
        exception is SqlException sqlException &&
        SqlServerErrors.IsTransient(sqlException);

    private TimeSpan CalculateDelay(int attempt)
    {
        var baseDelay = Math.Max(1, _options.RetryBaseDelayMilliseconds);
        var exponential = baseDelay * Math.Pow(2, attempt - 1);
        var capped = Math.Min(exponential, 10_000);
        var jitter = Random.Shared.Next(0, 100);
        return TimeSpan.FromMilliseconds(capped + jitter);
    }
}

/// <summary>Small timing helper shared by the executor and the script runner.</summary>
internal static class StopwatchExtensions
{
    public static TimeSpan ElapsedSince(this Stopwatch stopwatch)
    {
        stopwatch.Stop();
        return stopwatch.Elapsed;
    }
}
