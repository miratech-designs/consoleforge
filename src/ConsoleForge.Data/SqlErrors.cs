using Microsoft.Data.SqlClient;

namespace ConsoleForge.Data;

/// <summary>
/// Well-known error numbers. Convention for application procedures:
///   50001 validation, 50002 not found, 50003 conflict.
/// Anything outside 50000-50999 is left to the server's own semantics.
/// </summary>
public static class SqlErrorNumbers
{
    public const int Validation = 50001;
    public const int NotFound = 50002;
    public const int Conflict = 50003;

    // Engine errors we translate.
    public const int DuplicateKey = 2627;
    public const int DuplicateIndex = 2601;
    public const int ForeignKeyViolation = 547;
    public const int Deadlock = 1205;
    public const int Timeout = -2;
    public const int LoginFailed = 18456;
    public const int DatabaseUnavailable = 4060;
    public const int ServerUnavailable = 53;
}

public static class SqlServerErrors
{
    /// <summary>
    /// Failures that are safe to retry when the operation is idempotent and is
    /// not already inside a transaction.
    /// </summary>
    private static readonly HashSet<int> TransientNumbers =
    [
        SqlErrorNumbers.Timeout,
        SqlErrorNumbers.Deadlock,
        20,     // instance connection error
        64,     // connection terminated
        121,    // semaphore timeout
        233,    // connection reset
        1205,   // deadlock (repeated for readability)
        4060,   // database unavailable (failover)
        40197,  // service error
        40501,  // service busy
        40613,  // database unavailable (Azure SQL)
        49918,  // not enough resources
        49919,  // too many create/update operations
        49920,  // too many operations
        10053,  // transport error
        10054,  // transport error
        10060,  // network timeout
        11001,  // host not found
    ];

    public static bool IsTransient(SqlException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        foreach (SqlError error in exception.Errors)
        {
            if (TransientNumbers.Contains(error.Number))
            {
                return true;
            }
        }

        return false;
    }
}

public static class SqlServerExceptionTranslator
{
    /// <summary>
    /// Converts driver exceptions into the small, stable exception model that
    /// application and command code depends on.
    /// </summary>
    public static DataAccessException Translate(SqlException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var first = exception.Errors.Cast<SqlError>().FirstOrDefault();
        var number = first?.Number ?? 0;
        var message = first?.Message ?? exception.Message;

        return number switch
        {
            SqlErrorNumbers.Validation => new DataValidationException(message, number, exception),
            SqlErrorNumbers.NotFound => new RecordNotFoundException(message, number, exception),
            SqlErrorNumbers.Conflict => new ConflictException(message, number, exception),
            SqlErrorNumbers.DuplicateKey or SqlErrorNumbers.DuplicateIndex => new DuplicateRecordException(
                $"A record with the same unique value already exists. {message}", number, exception),
            SqlErrorNumbers.ForeignKeyViolation => new IntegrityViolationException(message, number, exception),
            SqlErrorNumbers.Deadlock => new TransientDataAccessException(message, number, exception),
            SqlErrorNumbers.DatabaseUnavailable or SqlErrorNumbers.ServerUnavailable or SqlErrorNumbers.LoginFailed =>
                new DatabaseUnavailableException(message, number, exception),
            _ => SqlServerErrors.IsTransient(exception)
                ? new TransientDataAccessException(message, number, exception)
                : new DataAccessException(message, number, exception),
        };
    }
}
