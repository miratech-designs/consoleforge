# Configuration

ConsoleForge uses `Microsoft.Extensions.Configuration`. Configuration is layered, so a
deployment can override a file setting without editing the file.

## 1. Precedence

Lowest to highest:

1. `appsettings.json` next to the executable
2. `appsettings.{DOTNET_ENVIRONMENT}.json` (default environment: `Production`)
3. User secrets when `DOTNET_ENVIRONMENT=Development`
4. `CONSOLEFORGE_*` environment variables
5. The file passed with `--config <file>` (JSON)
6. `--connection <string>` (connection string only)

`ASPNETCORE_ENVIRONMENT` is accepted as a fallback for `DOTNET_ENVIRONMENT`.

Environment variables use `__` for section separators and the `CONSOLEFORGE_` prefix:

```bash
export CONSOLEFORGE_ConsoleForge__Data__Provider=InMemory
export CONSOLEFORGE_ConnectionStrings__ConsoleForge='Server=localhost,1433;Database=ConsoleForge;...'
```

The doubled `ConsoleForge__Data` is intentional: the section is
`ConsoleForge:Data:Provider`.

## 2. Full key reference

### Connection and data

| Key | Default | Description |
| --- | --- | --- |
| `ConnectionStrings:ConsoleForge` | empty | SQL Server connection string. Empty means database commands report unavailable. |
| `ConsoleForge:Data:Provider` | `SqlServer` | `SqlServer` or `InMemory` (demo only). |
| `ConsoleForge:Data:CommandTimeoutSeconds` | `30` | Default command timeout; schema scripts use at least 120. |
| `ConsoleForge:Data:ConnectTimeoutSeconds` | `5` | Applied when the connection string does not set `Connect Timeout`. |
| `ConsoleForge:Data:EnableRetry` | `true` | Retry transient SQL failures outside transactions. |
| `ConsoleForge:Data:MaxRetryAttempts` | `3` | Total attempts, including the first. |
| `ConsoleForge:Data:RetryBaseDelayMilliseconds` | `250` | Exponential base; capped at 10 s; 0–99 ms jitter added. |
| `ConsoleForge:Data:ApplicationName` | `ConsoleForge` | Added to the SQL connection string for server-side tracing. |

The connection string can also be supplied with `--connection`. The `Data` section binds to
`SqlServerOptions`; see [data-access.md](data-access.md).

### Plugins

| Key | Default | Description |
| --- | --- | --- |
| `ConsoleForge:Plugins:Paths` | `[]` | Extra plugin roots, relative to the working directory or absolute. |
| `ConsoleForge:Plugins:Disabled` | `[]` | Plugin ids to skip (case-insensitive). |

Discovery order: `--plugin-dir` arguments, `Paths`, `<appbase>/plugins`, then the nearest
`artifacts/plugins` when walking up from the executable (only when `<appbase>/plugins` has
no plugins, so a published layout does not also load the development copies). Missing
folders are ignored. A plugin is a folder containing `plugin.json`; a folder with
assemblies but no manifest is reported as a failed plugin.

### Workers

| Key | Default | Description |
| --- | --- | --- |
| `ConsoleForge:Workers:AutoStart` | `false` | Start all registered workers when the interactive shell starts. |
| `ConsoleForge:Workers:MaxRestartAttempts` | `3` | Consecutive fault restarts before a worker is left faulted. |

One-shot CLI runs start workers only with `--with-workers`; the shell can start them with
`worker start <name>` regardless of `AutoStart`.

### TUI

| Key | Default | Description |
| --- | --- | --- |
| `ConsoleForge:Tui:ColorMode` | `Auto` | `Auto`, `None`, `Ansi16`, `Ansi256`, `TrueColor`. |
| `ConsoleForge:Tui:HistorySize` | `200` | Maximum history entries per user (minimum 20). |
| `ConsoleForge:Tui:MaxScrollbackLines` | `5000` | Logical scrollback lines retained (minimum 500). |

`NO_COLOR` (any non-empty value) and `--no-color` force monochrome. `COLORTERM` containing
`truecolor` or `24bit` selects `TrueColor`; a `TERM` containing `256` selects `Ansi256` when
the mode is `Auto`.

### Logging and paths

| Key | Default | Description |
| --- | --- | --- |
| `ConsoleForge:DataDirectory` | `~/.consoleforge` | History and default log location. Created at startup. |
| `ConsoleForge:Logging:Directory` | `<data>/logs` | Daily log file directory. |
| `ConsoleForge:Logging:Verbose` | `false` | Reserved for file-level verbose logging. |
| `Logging:LogLevel:Default` | `Information` | Minimum file log level. `--verbose` overrides it to `Debug`. |

Log files are named `consoleforge-yyyyMMdd.log` and are opened with shared read access so
`tail -f` works. CLI mode also writes warnings and errors to stderr; interactive mode never
does, because a stray line would corrupt the alternate screen.

### Plugin-specific settings

Plugins read their own subtree. The bundled examples use:

| Key | Default | Description |
| --- | --- | --- |
| `ConsoleForge:Plugins:Diagnostics:HeartbeatSeconds` | `5` | Heartbeat interval (1–3600). |
| `ConsoleForge:Plugins:Diagnostics:HeartbeatToConsole` | `false` | Also print heartbeats through `IOutput`. |
| `ConsoleForge:Plugins:Customers:RefreshSeconds` | `60` | Customer count refresh interval (5–3600). |

There is no host schema for these keys; the plugin owns its section. See
[extending.md](extending.md#26-configuration).

## 3. Example configuration

```json
{
  "ConnectionStrings": {
    "ConsoleForge": "Server=localhost,1433;Database=ConsoleForge;User Id=consoleforge_app;Password=use-a-secret;Encrypt=True;TrustServerCertificate=False"
  },
  "ConsoleForge": {
    "DataDirectory": "/var/lib/consoleforge",
    "Data": {
      "Provider": "SqlServer",
      "CommandTimeoutSeconds": 30,
      "ConnectTimeoutSeconds": 5,
      "EnableRetry": true,
      "MaxRetryAttempts": 3,
      "ApplicationName": "ConsoleForge"
    },
    "Plugins": {
      "Paths": ["/opt/consoleforge/plugins"],
      "Disabled": ["experimental"]
    },
    "Workers": {
      "AutoStart": true,
      "MaxRestartAttempts": 3
    },
    "Tui": {
      "ColorMode": "Auto",
      "HistorySize": 200,
      "MaxScrollbackLines": 5000
    },
    "Logging": {
      "Directory": "/var/log/consoleforge"
    }
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information"
    }
  }
}
```

## 4. Secrets

Never commit a real connection string, password or token.

- **Development:** `dotnet user-secrets set "ConnectionStrings:ConsoleForge" "..."` from
  `src/ConsoleForge.App`. The project has a `UserSecretsId`.
- **Local shell:** an exported `CONSOLEFORGE_ConnectionStrings__ConsoleForge` value.
- **CI:** a masked secret from the pipeline's secret store; do not echo it.
- **Production:** a managed secret (Key Vault, AWS Secrets Manager, 1Password CLI) injected
  as an environment variable or mounted file at deploy time. Prefer Managed Identity /
  Entra authentication over a password.

`config` intentionally prints only a sanitized target such as
`sql.example.com/ConsoleForge (sql authentication, encrypt=True)`. It never prints a user
id, password or the raw connection string. Logs follow the same rule.

`appsettings.Local.json` and `.env` files are ignored by Git; use `.env.example` as a
template only. Do not put secrets in it.

## 5. Validating configuration

```bash
consoleforge config
consoleforge --verbose config
consoleforge --config ./local.json config
```

`config` is the fastest way to see what the host actually bound. For a SQL connection, run
`db check` after `config`; it distinguishes a missing connection string (`3`), an unreachable
server (`3`) and a reachable server with a missing procedure (`1`).
