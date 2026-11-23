using System.Data;
using System.Diagnostics;
using System.Globalization;

using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace ConsoleForge.Data;

/// <summary>
/// ADO.NET implementation of <see cref="IStoredProcedureExecutor"/>. One
/// connection per call (pooled by the driver), one command, one mapped result set.
/// </summary>
public sealed class SqlStoredProcedureExecutor : IStoredProcedureExecutor
{
    private readonly ISqlConnectionFactory _connections;
    private readonly SqlServerOptions _options;
    private readonly SqlRetryPolicy _retry;
    private readonly ILogger<SqlStoredProcedureExecutor>? _logger;

    public SqlStoredProcedureExecutor(
        ISqlConnectionFactory connections,
        SqlServerOptions options,
        SqlRetryPolicy retry,
        ILogger<SqlStoredProcedureExecutor>? logger = null)
    {
        _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _retry = retry ?? throw new ArgumentNullException(nameof(retry));
        _logger = logger;
    }

    public async Task<StoredProcedureResult> ExecuteAsync(
        StoredProcedureCall procedureCall,
        CancellationToken cancellationToken = default) =>
        await RunAsync<object>(procedureCall, mapper: null, connection: null, transaction: null, allowRetry: true, cancellationToken)
            .ConfigureAwait(false);

    public async Task<StoredProcedureResult<T>> QueryAsync<T>(
        StoredProcedureCall procedureCall,
        IRowMapper<T> mapper,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        return await RunAsync(procedureCall, mapper, connection: null, transaction: null, allowRetry: true, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<T?> ScalarAsync<T>(
        StoredProcedureCall procedureCall,
        string outputParameter,
        CancellationToken cancellationToken = default)
    {
        var result = await ExecuteAsync(procedureCall, cancellationToken).ConfigureAwait(false);
        var value = result.GetOutput(outputParameter);
        if (value is null or DBNull)
        {
            return default;
        }

        if (value is T typed)
        {
            return typed;
        }

        var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        return (T)Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);
    }

    public async Task<IStoredProcedureSession> OpenSessionAsync(
        bool useTransaction = true,
        CancellationToken cancellationToken = default)
    {
        SqlConnection? connection = null;
        try
        {
            connection = await _connections.OpenAsync(cancellationToken).ConfigureAwait(false);
            SqlTransaction? transaction = useTransaction
                ? (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false)
                : null;

            return new Session(this, connection, transaction);
        }
        catch (SqlException exception)
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            throw SqlServerExceptionTranslator.Translate(exception);
        }
        catch
        {
            if (connection is not null)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
    }

    private async Task<StoredProcedureResult<T>> RunAsync<T>(
        StoredProcedureCall procedureCall,
        IRowMapper<T>? mapper,
        SqlConnection? connection,
        SqlTransaction? transaction,
        bool allowRetry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(procedureCall);
        procedureCall.Validate();

        if (connection is not null)
        {
            try
            {
                return await ExecuteCoreAsync(connection, transaction, procedureCall, mapper, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (SqlException exception)
            {
                throw TranslateFailure(procedureCall, exception);
            }
        }

        Task<StoredProcedureResult<T>> Operation(CancellationToken token) =>
            ExecuteOnNewConnectionAsync(procedureCall, mapper, token);

        try
        {
            return allowRetry
                ? await _retry.ExecuteAsync(Operation, cancellationToken).ConfigureAwait(false)
                : await Operation(cancellationToken).ConfigureAwait(false);
        }
        catch (SqlException exception)
        {
            // Translation happens after the retry policy has seen the raw driver
            // exception, otherwise transient SqlExceptions would be wrapped and
            // never retried.
            throw TranslateFailure(procedureCall, exception);
        }
    }

    private async Task<StoredProcedureResult<T>> ExecuteOnNewConnectionAsync<T>(
        StoredProcedureCall procedureCall,
        IRowMapper<T>? mapper,
        CancellationToken cancellationToken)
    {
        await using var connection = await _connections.OpenAsync(cancellationToken).ConfigureAwait(false);
        return await ExecuteCoreAsync(connection, transaction: null, procedureCall, mapper, cancellationToken)
            .ConfigureAwait(false);
    }

    private DataAccessException TranslateFailure(StoredProcedureCall procedureCall, SqlException exception)
    {
        _logger?.LogError(
            exception,
            "Stored procedure {Procedure} failed with SQL error {Number}.",
            procedureCall.Name,
            exception.Number);

        return SqlServerExceptionTranslator.Translate(exception);
    }

    private async Task<StoredProcedureResult<T>> ExecuteCoreAsync<T>(
        SqlConnection connection,
        SqlTransaction? transaction,
        StoredProcedureCall procedureCall,
        IRowMapper<T>? mapper,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var messages = new List<string>();

        void OnInfoMessage(object? sender, SqlInfoMessageEventArgs args)
        {
            foreach (SqlError error in args.Errors)
            {
                messages.Add(error.Message);
            }
        }

        connection.InfoMessage += OnInfoMessage;

        try
        {
            await using var command = BuildCommand(connection, transaction, procedureCall);

            var items = new List<T>();
            int recordsAffected;

            if (mapper is null)
            {
                recordsAffected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var reader = await command
                    .ExecuteReaderAsync(CommandBehavior.Default, cancellationToken)
                    .ConfigureAwait(false);

                try
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        items.Add(mapper.Map(reader));
                    }

                    // Drain any further result sets so output parameters are populated.
                    while (await reader.NextResultAsync(cancellationToken).ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            // Only the first result set is mapped.
                        }
                    }

                    recordsAffected = reader.RecordsAffected;
                }
                finally
                {
                    await reader.DisposeAsync().ConfigureAwait(false);
                }
            }

            var outputs = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            int? returnValue = null;

            foreach (SqlParameter parameter in command.Parameters)
            {
                if (parameter.Direction == ParameterDirection.ReturnValue)
                {
                    returnValue = parameter.Value is null or DBNull
                        ? null
                        : Convert.ToInt32(parameter.Value, CultureInfo.InvariantCulture);
                    continue;
                }

                if (parameter.Direction is ParameterDirection.Output or ParameterDirection.InputOutput)
                {
                    outputs[parameter.ParameterName.TrimStart('@')] =
                        parameter.Value is DBNull ? null : parameter.Value;
                }
            }

            stopwatch.Stop();
            _logger?.LogDebug(
                "Executed {Procedure} in {Elapsed} ms ({Rows} rows).",
                procedureCall.Name,
                stopwatch.Elapsed.TotalMilliseconds,
                items.Count);

            return new StoredProcedureResult<T>
            {
                Items = items,
                RecordsAffected = Math.Max(0, recordsAffected),
                ReturnValue = returnValue,
                OutputParameters = outputs,
                Messages = messages,
                Elapsed = stopwatch.Elapsed,
            };
        }
        finally
        {
            connection.InfoMessage -= OnInfoMessage;
        }
    }

    private SqlCommand BuildCommand(
        SqlConnection connection,
        SqlTransaction? transaction,
        StoredProcedureCall procedureCall)
    {
        var command = connection.CreateCommand();
        command.CommandText = procedureCall.Name;
        command.CommandType = CommandType.StoredProcedure;
        command.CommandTimeout = procedureCall.CommandTimeoutSeconds ?? _options.CommandTimeoutSeconds;

        if (transaction is not null)
        {
            command.Transaction = transaction;
        }

        foreach (var spec in procedureCall.Parameters)
        {
            var parameter = spec.Size is null
                ? command.Parameters.Add(spec.Name, spec.Type)
                : command.Parameters.Add(spec.Name, spec.Type, spec.Size.Value);

            parameter.Direction = spec.Direction;

            if (spec.Direction != ParameterDirection.Output)
            {
                parameter.Value = spec.Value ?? DBNull.Value;
            }

            if (spec.Precision is { } precision)
            {
                parameter.Precision = precision;
            }

            if (spec.Scale is { } scale)
            {
                parameter.Scale = scale;
            }
        }

        if (procedureCall.WantReturnValue)
        {
            var returnParameter = command.Parameters.Add("@RETURN_VALUE", SqlDbType.Int);
            returnParameter.Direction = ParameterDirection.ReturnValue;
        }

        return command;
    }

    private sealed class Session : IStoredProcedureSession
    {
        private readonly SqlStoredProcedureExecutor _executor;
        private readonly SqlConnection _connection;
        private readonly SqlTransaction? _transaction;
        private bool _completed;

        public Session(SqlStoredProcedureExecutor executor, SqlConnection connection, SqlTransaction? transaction)
        {
            _executor = executor;
            _connection = connection;
            _transaction = transaction;
        }

        public async Task<StoredProcedureResult> ExecuteAsync(
            StoredProcedureCall procedureCall,
            CancellationToken cancellationToken = default) =>
            await _executor.RunAsync<object>(
                    procedureCall,
                    mapper: null,
                    _connection,
                    _transaction,
                    allowRetry: false,
                    cancellationToken)
                .ConfigureAwait(false);

        public Task<StoredProcedureResult<T>> QueryAsync<T>(
            StoredProcedureCall procedureCall,
            IRowMapper<T> mapper,
            CancellationToken cancellationToken = default) =>
            _executor.RunAsync(procedureCall, mapper, _connection, _transaction, allowRetry: false, cancellationToken);

        public async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            if (_transaction is null)
            {
                throw new InvalidOperationException("This session does not own a transaction.");
            }

            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _completed = true;
        }

        public async Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            if (_transaction is null)
            {
                return;
            }

            await _transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            _completed = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (_transaction is not null)
            {
                if (!_completed)
                {
                    try
                    {
                        await _transaction.RollbackAsync().ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // The connection may already be broken; disposal is best effort.
                    }
                }

                await _transaction.DisposeAsync().ConfigureAwait(false);
            }

            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
