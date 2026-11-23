namespace ConsoleForge.Data;

/// <summary>
/// The whole data-access API available to repositories. Everything is a stored
/// procedure call or a transaction scope around several calls.
/// </summary>
public interface IStoredProcedureExecutor
{
    /// <summary>Runs a procedure that returns no rows (writes, DDL, health checks).</summary>
    Task<StoredProcedureResult> ExecuteAsync(StoredProcedureCall procedureCall, CancellationToken cancellationToken = default);

    /// <summary>Runs a procedure and maps every row of the first result set.</summary>
    Task<StoredProcedureResult<T>> QueryAsync<T>(
        StoredProcedureCall procedureCall,
        IRowMapper<T> mapper,
        CancellationToken cancellationToken = default);

    /// <summary>Reads a scalar output parameter from a write.</summary>
    Task<T?> ScalarAsync<T>(
        StoredProcedureCall procedureCall,
        string outputParameter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens one connection and (optionally) one transaction. All calls on the
    /// session share it. Transient retries are disabled inside a transaction
    /// because replaying a partially applied unit of work is unsafe.
    /// </summary>
    Task<IStoredProcedureSession> OpenSessionAsync(
        bool useTransaction = true,
        CancellationToken cancellationToken = default);
}

/// <summary>A unit of work that spans several stored procedures.</summary>
public interface IStoredProcedureSession : IAsyncDisposable
{
    Task<StoredProcedureResult> ExecuteAsync(StoredProcedureCall procedureCall, CancellationToken cancellationToken = default);

    Task<StoredProcedureResult<T>> QueryAsync<T>(
        StoredProcedureCall procedureCall,
        IRowMapper<T> mapper,
        CancellationToken cancellationToken = default);

    Task CommitAsync(CancellationToken cancellationToken = default);

    Task RollbackAsync(CancellationToken cancellationToken = default);
}
