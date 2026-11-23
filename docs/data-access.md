# Data access

ConsoleForge uses **ADO.NET and stored procedures only**. There is no EF Core, no Dapper,
no SQL text in repositories and no expression-tree mapping. The goals are predictable
performance, explicit SQL types, a small exception surface and a database contract that a
DBA can review independently of the C# code.

---

## 1. Architecture

```text
Repository (plugin)
   │  StoredProcedureCall("dbo.usp_Customer_List")
   │    .With(SqlParameterSpec.Text("@Search", search),
   │          SqlParameterSpec.Int("@Limit", limit))
   │  IRowMapper<Customer>
   ▼
IStoredProcedureExecutor
   │  retry policy (transient only, never inside a transaction)
   ▼
ISqlConnectionFactory ──► Microsoft.Data.SqlClient ──► SQL Server
   │
   └── SqlServerExceptionTranslator ──► DataAccessException hierarchy
```

| Type | Responsibility |
| --- | --- |
| `SqlServerOptions` | Connection string + execution policy |
| `ISqlConnectionFactory` | Opens pooled connections; sanitized `Describe()` |
| `StoredProcedureCall` | Validated proc name, ordered parameters, timeout, return value |
| `SqlParameterSpec` | Explicit `SqlDbType`, direction, size, precision/scale |
| `IRowMapper<T>` | Hand-written row → object mapping |
| `IStoredProcedureExecutor` | One call or a shared session |
| `SqlRetryPolicy` | Exponential backoff with jitter for transient SQL errors |
| `SqlServerExceptionTranslator` | SQL error numbers → typed exceptions |
| `SqlScriptRunner` | `GO`-separated script execution for bootstrap |
| `SqlServerDatabaseAdmin` | `CREATE/DROP DATABASE` (the only SQL text in C#) |

---

## 2. Configuration

`SqlServerOptions` binds from `ConsoleForge:Data`; the connection string comes from
`ConnectionStrings:ConsoleForge`.

```json
{
  "ConnectionStrings": {
    "ConsoleForge": "Server=localhost,1433;Database=ConsoleForge;User Id=app;Password=...;Encrypt=True;TrustServerCertificate=False"
  },
  "ConsoleForge": {
    "Data": {
      "Provider": "SqlServer",
      "CommandTimeoutSeconds": 30,
      "ConnectTimeoutSeconds": 5,
      "EnableRetry": true,
      "MaxRetryAttempts": 3,
      "RetryBaseDelayMilliseconds": 250,
      "ApplicationName": "ConsoleForge"
    }
  }
}
```

| Setting | Default | Behavior |
| --- | --- | --- |
| `Provider` | `SqlServer` | `InMemory` selects the demo repository in the Customers plugin |
| `CommandTimeoutSeconds` | `30` | Default `SqlCommand.CommandTimeout`; scripts use at least 120 |
| `ConnectTimeoutSeconds` | `5` | Applied when the connection string does not set `Connect Timeout` |
| `EnableRetry` | `true` | Disables all automatic retries when false |
| `MaxRetryAttempts` | `3` | Total attempts, including the first |
| `RetryBaseDelayMilliseconds` | `250` | Exponential base, capped at 10 s, plus 0–99 ms jitter |
| `ApplicationName` | `ConsoleForge` | Added to the connection string for server-side tracing |

`ISqlConnectionFactory.Describe()` returns `server/database (authentication, encrypt=...)`.
It never includes user ids, passwords or full connection strings. `config` and `db check`
use it.

### Connection string guidance

- Always set `Encrypt=True` outside a local disposable container.
- Prefer `TrustServerCertificate=False` with a trusted certificate chain.
- Use `Integrated Security=True` on Windows domain hosts, or an access token /
  `Authentication=Active Directory Default` where supported by the driver.
- Keep `Pooling=True` (default). Do not open/close connections in tight loops; the executor
  opens one per call and closes it, which returns it to the pool.
- Set `Application Name` for easier correlation in `sys.dm_exec_sessions`.

---

## 3. Making a call

```csharp
public async Task<IReadOnlyList<Customer>> ListAsync(
    string? search,
    int limit,
    CancellationToken cancellationToken)
{
    var call = StoredProcedureCall.To("dbo.usp_Customer_List")
        .With(
            SqlParameterSpec.Text("@Search", string.IsNullOrWhiteSpace(search) ? null : search.Trim(), 200),
            SqlParameterSpec.Int("@Limit", Math.Clamp(limit, 1, 500)));

    var result = await _executor.QueryAsync(call, CustomerMapper.Instance, cancellationToken);
    return result.Items;
}
```

`StoredProcedureCall.To` validates `proc` or `schema.proc` with an allow-list; a value such
as `dbo.usp_X; DROP TABLE ...` throws before reaching the server. Parameter names are
normalized (`Id` → `@Id`) and duplicates are rejected at validation time.

### Parameter factories

| Factory | SQL type | Notes |
| --- | --- | --- |
| `Text(name, value, size)` | `nvarchar(size)` | size defaults to 4000 |
| `Int(name, value)` | `int` | `null` → `DBNull` |
| `BigInt`, `Bit`, `Guid`, `Decimal` | matching type | `Decimal` defaults to 18,2 |
| `DateTimeUtc(name, value)` | `datetime2(3)` | converts `DateTimeOffset` to UTC `DateTime` |
| `Output(name, type, size)` | output | no value; reads from `OutputParameters` |
| `InputOutput(name, type, value, size)` | input/output | both directions |
| `IntOutput`, `TextOutput` | output int / nvarchar | convenience |
| `new SqlParameterSpec(...)` | any | full control over direction/size/precision/scale |

There is no value-type inference. A `decimal` sent as `float`, or a string sent as
`varchar(50)`, is a bug the compiler should not hide.

---

## 4. Mapping rows

One mapper class per result shape:

```csharp
private sealed class CustomerMapper : IRowMapper<Customer>
{
    public static readonly CustomerMapper Instance = new();

    public Customer Map(SqlDataReader reader) =>
        new(
            reader.GetGuid("Id"),
            reader.GetString("Name"),
            reader.GetString("Email"),
            reader.GetNullableString("Company"),
            reader.GetString("Status"),
            reader.GetInt32("Version"),
            new DateTimeOffset(reader.GetUtcDateTime("CreatedUtc")),
            new DateTimeOffset(reader.GetUtcDateTime("UpdatedUtc")));
}
```

`DbReaderExtensions` provides `GetString`, `GetNullableString`, `GetInt32`,
`GetNullableInt32`, `GetInt64`, `GetBoolean`, `GetDecimal`, `GetGuid`, `GetUtcDateTime`,
`GetNullableUtcDateTime` and `GetBytes`.

Rules:

- Read every column the SELECT returns, in a stable order.
- Never use `SELECT *`; add columns explicitly so a schema change cannot silently shift
  the contract.
- Keep mapping mechanical. Business decisions belong in domain code.
- Prefer `record` domain types; `with` expressions make updates readable.
- Store UTC (`datetime2`) and convert at the edge. The mappers use
  `DateTime.SpecifyKind(..., Utc)`.
- The executor reads only the **first** result set. Additional result sets are drained so
  output parameters are populated; use a separate call if you need more shapes.

---

## 5. Return values, output parameters and affected rows

```csharp
var result = await _executor.ExecuteAsync(
    StoredProcedureCall.To("dbo.usp_Customer_Delete")
        .With(SqlParameterSpec.Guid("@Id", id))
        .WithReturnValue(),
    cancellationToken);

return result.ReturnValue is > 0;
```

- `WithReturnValue()` adds `@RETURN_VALUE` (`int`).
- `OutputParameters` keys omit the leading `@`; `GetOutput`/`GetRequiredInt` read them.
- `RecordsAffected` is the reader's value; **it is `-1` when the procedure uses
  `SET NOCOUNT ON`**. Prefer an explicit return value or a result row for outcomes that
  matter. `usp_Customer_Delete` returns `1` and throws `50002` when nothing was deleted.
- `Messages` contains `PRINT`/`RAISERROR` informational text, not failures. Failures are
  exceptions.

For a single output value, `ScalarAsync<T>(call, "Id")` executes the call and converts the
named output parameter.

---

## 6. Transactions

Use a session when several procedures form one unit of work:

```csharp
await using var session = await _executor.OpenSessionAsync(useTransaction: true, cancellationToken);
try
{
    foreach (var input in inputs)
    {
        await session.ExecuteAsync(callFor(input), cancellationToken);
    }

    await session.CommitAsync(cancellationToken);
}
catch
{
    await session.RollbackAsync(CancellationToken.None);
    throw;
}
```

- One connection, one transaction, no connection churn.
- Retries are **disabled** inside a session: replaying part of a transaction is unsafe.
  Put the retry at the session boundary only if the entire unit is idempotent.
- Dispose without commit rolls back (best effort) and closes the connection.
- Keep transactions short. Do not render output or wait for input inside one.
- Stored procedures should use `SET XACT_ABORT ON` for multi-statement writes so a
  statement failure aborts the transaction predictably.

---

## 7. Retries

`SqlRetryPolicy` retries only `SqlException`s whose error number is in a transient set
(timeouts, deadlocks, connection resets, Azure SQL throttling/failover) and only when the
operation is **not** inside a transaction and the caller has not cancelled.

```text
attempt 1 ── transient ──► delay ≈ 250 ms + jitter
attempt 2 ── transient ──► delay ≈ 500 ms + jitter
attempt 3 ── transient ──► give up
```

Design implications:

- Reads and single idempotent writes are safe to retry.
- A non-idempotent write (for example "insert without a natural key") must not be blindly
  retried. Use an idempotency key, `MERGE`, or an outbox.
- Deadlocks are retried by the policy, but the procedure should also be written to minimize
  lock duration and access tables in a consistent order.
- Retry is not a substitute for timeouts or circuit breaking; see
  [production-readiness.md](production-readiness.md).

---

## 8. Error model

`SqlServerExceptionTranslator` maps the first `SqlError`:

| SQL number | Exception | Typical cause |
| --- | --- | --- |
| `50001` | `DataValidationException` | Procedure rejected input |
| `50002` | `RecordNotFoundException` | Requested row is gone |
| `50003` | `ConflictException` | Optimistic concurrency or duplicate business key |
| `2627`, `2601` | `DuplicateRecordException` | Unique constraint/index |
| `547` | `IntegrityViolationException` | Foreign key/check constraint |
| `1205` | `TransientDataAccessException` | Deadlock |
| `4060`, `53`, `18456` | `DatabaseUnavailableException` | Missing DB, host or login failure |
| other transient | `TransientDataAccessException` | Timeout, failover, throttling |
| anything else | `DataAccessException` | Untranslated server/driver error |

The dispatcher maps these to exit codes:

- `DatabaseUnavailableException` → `3`
- `DataValidationException` → `2`
- other `DataAccessException` → `1`

Never parse error text in application code. Use the number.

### Procedure convention

```sql
IF @Name IS NULL OR LTRIM(RTRIM(@Name)) = N''
    THROW 50001, N'Customer name is required.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.Customers WHERE Id = @Id)
    THROW 50002, N'Customer was not found.', 1;

IF EXISTS (SELECT 1 FROM dbo.Customers WHERE Id = @Id AND Version <> @Version)
    THROW 50003, N'Customer was modified by someone else.', 1;
```

Reserve `50000–50999` for application errors. Keep messages user-safe: they surface in the
CLI and shell.

---

## 9. Schema and procedures in this repository

### Tables

`dbo.Customers`:

| Column | Type | Notes |
| --- | --- | --- |
| `Id` | `uniqueidentifier` | PK, `NEWSEQUENTIALID()` default |
| `Name` | `nvarchar(200)` | required |
| `Email` | `nvarchar(320)` | unique (case-insensitive by default collation) |
| `Company` | `nvarchar(200)` | nullable |
| `Status` | `nvarchar(32)` | `active`, `inactive`, `prospect` |
| `Version` | `int` | optimistic concurrency, starts at 1 |
| `CreatedUtc` | `datetime2(3)` | default `SYSUTCDATETIME()` |
| `UpdatedUtc` | `datetime2(3)` | updated on every write |

### Procedures

| Procedure | Contract |
| --- | --- |
| `dbo.usp_System_Ping` | One row: `DatabaseName`, `ServerName`, `ProductVersion`, `ServerUtc` |
| `dbo.usp_Customer_List` | `@Search` (nullable), `@Limit` (1–500); rows ordered by name/email |
| `dbo.usp_Customer_Get` | `@Id`; zero or one row |
| `dbo.usp_Customer_Create` | Validates, rejects duplicate email (`50003`), returns the inserted row |
| `dbo.usp_Customer_Update` | Version check (`50003`), duplicate email check, returns the updated row |
| `dbo.usp_Customer_Delete` | `50002` when missing; `RETURN 1` when deleted |
| `dbo.usp_Customer_Upsert` | Import by email; insert or update inside the caller's transaction |

All procedures use `SET NOCOUNT ON` and `CREATE OR ALTER` for idempotent deployment.

---

## 10. Scripts and bootstrap

`db/10_schema.sql`, `db/20_procedures.sql` and `db/30_seed.sql` are copied next to the
executable and executed by:

| Command | Effect |
| --- | --- |
| `db check` | Calls `dbo.usp_System_Ping`; prints server/database/version/time |
| `db init` | Creates the database if missing, then applies schema, procedures and seed |
| `db procs` | Re-applies `20_procedures.sql` |
| `db seed` | Re-applies `30_seed.sql` |
| `db reset --yes` | Drops, recreates and reapplies everything; refuses `master`, `model`, `msdb`, `tempdb` |

`SqlBatchSplitter` splits on lines containing only `GO` (case-insensitive, optional
semicolon). It is a bootstrap tool, not a T-SQL parser: a `GO` inside a string literal or
block comment would be treated as a separator. Keep scripts simple or use a real migration
runner.

`SqlServerDatabaseAdmin` is the single exception to "no SQL in C#" because `CREATE/DROP
DATABASE` cannot be parameterized and cannot live inside the database being created. The
database name is validated against `^[A-Za-z0-9_ #$@-]+$` and quoted; no other user input is
concatenated.

### Production migrations

Replace the bootstrap runner with one of:

- **DbUp** (small, script-based, works well with this repo layout),
- **Flyway** or **Liquibase** (cross-database, good audit trail),
- **SSDT/DACPAC** (SQL Server-native, schema comparison),
- your DBA team's pipeline.

Requirements for whichever tool you choose:

1. Every migration has a unique, ordered, immutable identifier.
2. Applied migrations are recorded in a journal table.
3. Migrations are reviewed and tested against a production-like schema.
4. Destructive changes are backward compatible for at least one release
   (expand → migrate → contract).
5. `db init` remains a local convenience only and is never run against production by the
   application.

---

## 11. Security

- **Least privilege.** The application login needs `EXECUTE` on the application schema, not
  `db_owner`. Create a role such as `consoleforge_app` and grant only the procedures it
  calls.
- **No dynamic SQL in procedures** unless unavoidable; if used, `sp_executesql` with typed
  parameters and an allow-list for identifiers.
- **Parameterized everywhere.** The executor only sends parameters; procedure names and
  identifiers are validated.
- **No secrets in logs.** `Describe()` is sanitized. Do not log connection strings or
  parameters that may contain personal data.
- **TLS.** `Encrypt=True`; validate certificates outside local containers.
- **Row-level concerns.** This POC has no tenant column. A multi-tenant deployment should
  add `TenantId` to every table, include it in every procedure predicate, and consider
  row-level security as defense in depth.
- **PII.** The sample uses names/emails. Production should classify, minimize, encrypt at
  rest where required and define retention/deletion procedures.

---

## 12. Performance

- **Connection pooling** is on by default. `OpenAsync`/dispose per call is correct; do not
  cache `SqlConnection` objects.
- **Async all the way.** No `.Result` or `.Wait()` in the data path.
- **Project only needed columns** and cap list sizes (`@Limit` max 500). Add paging
  (`@Offset`/keyset) before exposing large tables.
- **Set-based procedures.** Avoid per-row procedure calls in loops; the import path uses a
  session because each row is a separate business operation, but bulk import should use a
  table-valued parameter or `SqlBulkCopy` with a staging table.
- **Timeouts.** Command timeout is policy, not a suggestion. Long reports should run with an
  explicit longer timeout and progress reporting.
- **Indexes.** `Email` is unique; `Name` is indexed. Validate query plans against real data
  volume, especially the `LIKE '%term%'` search. For large tables, use full-text search or
  a dedicated search store.
- **`datetime2(3)`** is enough for millisecond ordering and avoids the range limits of
  `datetime`.
- **Measure.** Add `Stopwatch`/Activity around commands in production telemetry; the
  executor already logs elapsed time at debug level.

---

## 13. Testing the data layer

### Without a database

- Test `StoredProcedureCall`/`SqlParameterSpec` validation.
- Test `SqlBatchSplitter` with representative scripts.
- Test `SqlIdentifier` allow-lists, including injection attempts.
- Test repositories with a fake `IStoredProcedureExecutor`:

```csharp
var executor = new RecordingExecutor(
    queryResult: new StoredProcedureResult<Customer> { Items = [customer] });

var repository = new SqlCustomerRepository(executor);
var customers = await repository.ListAsync("ada", 10);

Assert.AreEqual(SqlCustomerRepository.ListProcedure, executor.LastCall.Name);
Assert.AreEqual("ada", executor.LastCall.Parameters[0].Value);
```

### With a database

1. Start `docker compose up -d`.
2. Set a test connection string (CI secret).
3. Run `db reset --yes`.
4. Exercise every procedure and assert typed exceptions for `50001`/`50002`/`50003`.
5. Run concurrency tests: two updates with the same version → exactly one wins.
6. Drop or dispose the container.

Never let integration tests share a database with developers or production.

---

## 14. Adding a new stored procedure

1. Add the `CREATE OR ALTER PROCEDURE` to `db/20_procedures.sql` (or a new numbered file).
2. Decide inputs, outputs and the error contract (`50001`/`50002`/`50003`).
3. Add a `StoredProcedureCall` composition method or repository method.
4. Add an `IRowMapper<T>` if it returns rows.
5. Add unit tests for parameter construction and validation.
6. Add an integration test that proves the procedure contract.
7. Update [commands.md](commands.md) only if a user-visible command changed.
8. Apply with `db procs` locally; deploy through the migration pipeline elsewhere.

Guidelines for the procedure itself:

- `SET NOCOUNT ON`; `SET XACT_ABORT ON` for multi-statement writes.
- Validate all inputs and `THROW` application errors with clear messages.
- Use `SYSUTCDATETIME()` for timestamps.
- Return the final row for create/update so the caller needs one round trip.
- Use `RETURN` for a simple success/affected signal, not for error codes.
- Do not return multiple result shapes expected to be consumed as one.
- Avoid `SELECT *`.
- Grant `EXECUTE` to the application role as part of the migration.
