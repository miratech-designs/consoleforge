# ADR 0005: Layered configuration and secret handling

- Status: Accepted
- Date: 2026-11-22

## Context

The host needs local defaults, environment overrides, a way to point at a SQL Server and a
safe story for secrets. Configuration must be inspectable without leaking credentials.

## Decision

- Use `Microsoft.Extensions.Configuration` with this precedence: appsettings, environment
  file, user secrets in Development, `CONSOLEFORGE_*` environment variables, `--config`
  file, then `--connection` for the connection string only.
- Bind `ConsoleForge:Data` to `SqlServerOptions`; read the connection string from
  `ConnectionStrings:ConsoleForge` or `--connection`.
- Plugins own their own configuration subtree; no host schema for plugin settings.
- `config` prints only a sanitized target (`server/database (auth, encrypt=...)`). Never log
  or print connection strings, user ids or passwords.
- Never commit secrets. Use user secrets locally and a managed secret store in deployment.

## Consequences

- The same artifact works in development, CI and production with environment-driven changes.
- Secret rotation does not require rebuilding the image.
- Configuration mistakes are visible through `config` and `db check` without exposing
  credentials.
- Configuration is process-start only; changing a file requires a restart.
