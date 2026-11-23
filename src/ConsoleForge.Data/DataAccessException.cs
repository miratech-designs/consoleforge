namespace ConsoleForge.Data;

/// <summary>Base type for every database failure surfaced to the application.</summary>
public class DataAccessException : Exception
{
    public DataAccessException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public DataAccessException(string message, int sqlErrorNumber, Exception? innerException = null)
        : base(message, innerException)
    {
        SqlErrorNumber = sqlErrorNumber;
    }

    /// <summary>SQL Server error number when the failure came from the server.</summary>
    public int? SqlErrorNumber { get; }
}

/// <summary>Server unreachable, database missing, login failed, network timeout.</summary>
public sealed class DatabaseUnavailableException : DataAccessException
{
    public DatabaseUnavailableException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public DatabaseUnavailableException(string message, int sqlErrorNumber, Exception? innerException = null)
        : base(message, sqlErrorNumber, innerException)
    {
    }
}

/// <summary>Transient failure (deadlock, throttling, failover) that is safe to retry.</summary>
public sealed class TransientDataAccessException : DataAccessException
{
    public TransientDataAccessException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public TransientDataAccessException(string message, int sqlErrorNumber, Exception? innerException = null)
        : base(message, sqlErrorNumber, innerException)
    {
    }
}

/// <summary>A uniqueness constraint rejected the write.</summary>
public sealed class DuplicateRecordException : DataAccessException
{
    public DuplicateRecordException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public DuplicateRecordException(string message, int sqlErrorNumber, Exception? innerException = null)
        : base(message, sqlErrorNumber, innerException)
    {
    }
}

/// <summary>A procedure signalled that the requested record does not exist.</summary>
public sealed class RecordNotFoundException : DataAccessException
{
    public RecordNotFoundException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public RecordNotFoundException(string message, int sqlErrorNumber, Exception? innerException = null)
        : base(message, sqlErrorNumber, innerException)
    {
    }
}

/// <summary>Business validation performed inside a stored procedure.</summary>
public sealed class DataValidationException : DataAccessException
{
    public DataValidationException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public DataValidationException(string message, int sqlErrorNumber, Exception? innerException = null)
        : base(message, sqlErrorNumber, innerException)
    {
    }
}

/// <summary>Optimistic concurrency or application-level conflict.</summary>
public sealed class ConflictException : DataAccessException
{
    public ConflictException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public ConflictException(string message, int sqlErrorNumber, Exception? innerException = null)
        : base(message, sqlErrorNumber, innerException)
    {
    }
}

/// <summary>Foreign key or check constraint violation.</summary>
public sealed class IntegrityViolationException : DataAccessException
{
    public IntegrityViolationException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }

    public IntegrityViolationException(string message, int sqlErrorNumber, Exception? innerException = null)
        : base(message, sqlErrorNumber, innerException)
    {
    }
}
