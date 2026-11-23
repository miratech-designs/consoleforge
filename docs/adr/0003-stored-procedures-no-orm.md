# ADR 0003: Stored procedures only, no ORM

- Status: Accepted
- Date: 2026-11-22

## Context

The data layer must use SQL Server stored procedures rather than ad-hoc SQL or lambda-based
query builders. EF Core and similar ORMs add mapping overhead, hidden SQL, and a large
surface that is hard to review against a DBA-owned procedure contract.

## Decision

- Business data access goes through `StoredProcedureCall`, explicit `SqlParameterSpec`
  types, `IRowMapper<T>` implementations and `IStoredProcedureExecutor`.
- No SQL text in repositories; no EF Core, Dapper or reflection-based mapping.
- Procedures use `CREATE OR ALTER`, `SET NOCOUNT ON`, and application error numbers
  `50001` (validation), `50002` (not found), `50003` (conflict).
- The executor translates `SqlException` into a small exception hierarchy and retries only
  transient failures outside a transaction.
- The sole exception to "no SQL in C#" is database-level `CREATE/DROP DATABASE`/`DB_ID` in
  `SqlServerDatabaseAdmin`, because those cannot be parameterized or placed inside the
  database being created. Names are allow-listed and quoted.

## Consequences

- SQL is reviewable independently and uses explicit types, sizes and directions.
- Mapping is boring, debuggable and fast; a new result shape needs a small mapper class.
- Developers must write parameter calls and mappers instead of LINQ; that is intentional.
- Schema changes require coordinated procedure and mapper updates; integration tests are
  the guardrail.
