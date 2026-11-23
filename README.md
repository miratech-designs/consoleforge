# ConsoleForge

A proof-of-concept **.NET 10 console application** that is both a scriptable CLI and a
full-screen interactive terminal UI — with a plugin architecture, background workers and
a stored-procedure-only SQL Server data layer.

ConsoleForge is deliberately built **without a TUI framework, CLI framework, ORM or
mapping library**. The terminal engine, command parser and plugin host are first-party code
so every moving part is visible, testable and replaceable.

```
┌─────────────────────────────────────────────────────────────────────────────┐
│ • ConsoleForge 0.1.0        22 commands · 2 plugins · workers 0/2           │
├─────────────────────────────────────────────────────────────────────────────┤
│ Customers (3)                                                               │
│ ┌──────────┬──────────────┬─────────────────┬────────────────┬──────────┐   │
│ │ Id       │ Name         │ Email           │ Company        │ Status   │   │
│ ├──────────┼──────────────┼─────────────────┼────────────────┼──────────┤   │
│ │ 11111111 │ Ada Lovelace │ ada@example.com │ Analytical ... │ active   │   │
│ └──────────┴──────────────┴─────────────────┴────────────────┴──────────┘   │
│                                                                             │
│ ❯ customer list --search ada                                                │
├─────────────────────────────────────────────────────────────────────────────┤
│ ✓ customer list (18 ms)              F1 help  Tab complete  Ctrl+Q quit      │
└─────────────────────────────────────────────────────────────────────────────┘
```

---

## Highlights

- **Two hosts, one command model.** `consoleforge customer list` and typing
  `customer list` in the interactive shell execute the same command object; only the
  output sink differs.
- **Native TUI engine.** ANSI/VT output, double-buffered screen, cell-level diffing,
  resize handling, themes, Unicode/ASCII glyph sets, scrollback, history, tab completion
  and a help overlay. `Console.ReadKey` does the input decoding.
- **Plugin architecture.** Assemblies are discovered from `plugins/` folders, validated
  against a `plugin.json` manifest, loaded in isolated `AssemblyLoadContext`s and can add
  commands, workers and arbitrary DI services. A broken plugin contributes nothing.
- **Stored procedures only.** Business data access is `StoredProcedureCall` +
  explicit `IRowMapper<T>` implementations. No SQL strings in C#, no EF Core, no
  reflection-based mapping.
- **Deterministic host.** Registration happens before the service provider is built;
  command conflicts fail at startup; one-shot runs return stable exit codes.
- **Production path documented.** Configuration, secrets, migrations, observability,
  plugin governance, packaging, testing and a go-live checklist are in
  [docs/production-readiness.md](docs/production-readiness.md).

---

## Requirements

| Tool | Version |
| --- | --- |
| .NET SDK | 10.0.100 or later (`global.json` pins the feature band) |
| SQL Server | 2019+ for database features (optional; an in-memory demo mode exists) |
| OS | macOS, Linux or Windows (Windows Terminal recommended) |

First-party packages only: `Microsoft.Extensions.*`, `Microsoft.Data.SqlClient` and
MSTest. Versions are centralized in [`Directory.Packages.props`](Directory.Packages.props).

---

## Quick start

```bash
dotnet build ConsoleForge.slnx
dotnet test  --solution ConsoleForge.slnx

# One-shot CLI
dotnet run --project src/ConsoleForge.App -- --version
dotnet run --project src/ConsoleForge.App -- plugins
dotnet run --project src/ConsoleForge.App -- help customer list

# Interactive shell (run in a real terminal)
dotnet run --project src/ConsoleForge.App
```

### Try it without SQL Server

The Customers plugin ships with an in-memory repository for evaluation only. It is
process-local, so each one-shot command starts from the same three demo rows.

```bash
export CONSOLEFORGE_ConsoleForge__Data__Provider=InMemory

dotnet run --project src/ConsoleForge.App -- customer list
dotnet run --project src/ConsoleForge.App -- customer get 11111111-1111-1111-1111-111111111111
dotnet run --project src/ConsoleForge.App -- customer add "Katherine Johnson" katherine@example.com --company NASA
dotnet run --project src/ConsoleForge.App -- --json customer list --limit 5
```

`Provider` is under `ConsoleForge:Data`, hence the doubled segment in the environment
variable name. See [Configuration](#configuration).

### Try it with SQL Server

```bash
docker compose up -d                       # SQL Server 2022 on localhost:1433

export CONSOLEFORGE_ConnectionStrings__ConsoleForge=\
"Server=localhost,1433;Database=ConsoleForge;User Id=sa;Password=ConsoleForge!Passw0rd;Encrypt=True;TrustServerCertificate=True"

dotnet run --project src/ConsoleForge.App -- db check
dotnet run --project src/ConsoleForge.App -- db init
dotnet run --project src/ConsoleForge.App -- customer list
```

`db init` creates the database when missing, then applies schema, stored procedures and
idempotent seed data. `db reset --yes` is destructive and refuses system databases.

---

## Commands

| Command | Purpose |
| --- | --- |
| `help [command]` | General help or detailed help for a command/group |
| `commands [--all]` | List registered commands |
| `version` | Host, runtime and platform versions |
| `config` | Effective non-secret configuration |
| `clear` / `cls` | Clear screen or scrollback |
| `exit` / `quit` / `q` | Leave the shell |
| `db check` | Call `dbo.usp_System_Ping` |
| `db init` | Create database, apply schema/procedures/seed |
| `db procs` | Re-apply stored procedures |
| `db seed` | Re-apply sample data |
| `db reset --yes` | Drop and recreate (destructive) |
| `echo` | Diagnostics: quoting/options demonstration |
| `sysinfo` | Host, process, memory and plugin summary |
| `plugins` | Plugin inventory and load state |
| `worker list\|start\|stop\|restart` | Supervise background workers |
| `sleep <seconds>` | Cancellable delay |
| `customer list` | List/filter customers |
| `customer get <id>` | Show one customer |
| `customer add <name> <email>` | Create |
| `customer update <id>` | Update (optimistic concurrency) |
| `customer delete <id> --yes` | Delete |
| `customer import <file.csv>` | Transactional upsert by email |

Full reference: [docs/commands.md](docs/commands.md).

### Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Success |
| `1` | Command or unexpected failure |
| `2` | Usage error (bad verb, option, argument or confirmation) |
| `3` | Dependency unavailable (SQL Server unreachable/not configured) |
| `130` | Cancelled with Ctrl+C |

---

## Solution layout

```text
ConsoleForge.slnx                  .slnx solution (SDK 10 format)
Directory.Build.props              shared compiler/analyzer settings
Directory.Build.targets            plugin staging into artifacts/plugins
Directory.Packages.props           central package versions
global.json                        SDK pin + Microsoft.Testing.Platform opt-in

src/
  ConsoleForge.Contracts/          stable extension contracts (commands, output, plugins, workers)
  ConsoleForge.Data/               ADO.NET data layer: executor, mappers, retry, scripts
  ConsoleForge.Tui/                native ANSI screen buffer, terminal, input, widgets
  ConsoleForge.App/                composition root, CLI/TUI hosts, built-in commands

plugins/
  ConsoleForge.Plugins.Diagnostics/ echo, sysinfo, plugins, workers, sleep + heartbeat
  ConsoleForge.Plugins.Customers/   domain, SQL + in-memory repositories, commands, worker

tests/
  ConsoleForge.Contracts.Tests/    parser, table, exit codes
  ConsoleForge.Data.Tests/         script splitter, identifiers, parameters, options
  ConsoleForge.Tui.Tests/          buffer, wrap, input line, scrollback, tables

db/
  10_schema.sql                    idempotent table/index creation
  20_procedures.sql                CREATE OR ALTER stored procedures
  30_seed.sql                      idempotent MERGE seed data

docs/                              architecture, extending, data access, TUI, production
scripts/                           smoke test, in-memory demo, DB bootstrap, publish
samples/customers.csv              import example
```

The host never references plugin assemblies. `ProjectReference`s with
`ReferenceOutputAssembly="false"` exist only to build them in order; discovery is always
runtime folder-based, identical in development and production.

---

## Configuration

Precedence, lowest to highest:

1. `appsettings.json` next to the executable
2. `appsettings.{DOTNET_ENVIRONMENT}.json` (`Production` by default)
3. User secrets (Development only; `UserSecretsId` is set)
4. `CONSOLEFORGE_*` environment variables (`__` separates sections)
5. `--config <file>` JSON file
6. `--connection <string>` and other bootstrap overrides

Common settings:

| Key | Default | Notes |
| --- | --- | --- |
| `ConnectionStrings:ConsoleForge` | empty | SQL Server connection string |
| `ConsoleForge:Data:Provider` | `SqlServer` | `InMemory` is demo-only |
| `ConsoleForge:Data:CommandTimeoutSeconds` | `30` | Per-command timeout |
| `ConsoleForge:Data:EnableRetry` | `true` | Transient SQL retries |
| `ConsoleForge:Plugins:Paths` | `[]` | Extra plugin roots |
| `ConsoleForge:Plugins:Disabled` | `[]` | Plugin ids to skip |
| `ConsoleForge:Workers:AutoStart` | `false` | Start workers in the shell |
| `ConsoleForge:Tui:ColorMode` | `Auto` | `None`, `Ansi16`, `Ansi256`, `TrueColor` |
| `ConsoleForge:Tui:HistorySize` | `200` | Per-user history entries |
| `ConsoleForge:Logging:Directory` | `~/.consoleforge/logs` | Daily rolling file |

Full reference and examples: [docs/configuration.md](docs/configuration.md).

Secrets must never be committed. Use user secrets in Development, environment variables
or a secret manager (Key Vault, AWS Secrets Manager, 1Password CLI) in deployment; the
`config` command only prints a sanitized connection description.

---

## Extending in one minute

A plugin is a class library with `<IsPlugin>true</IsPlugin>`, a `plugin.json`, and one
`IPluginModule`:

```csharp
public sealed class HelloPlugin : IPluginModule
{
    public PluginDescriptor Descriptor { get; } = new()
    {
        Id = "hello",
        Name = "Hello",
        Version = new Version(1, 0, 0),
    };

    public void Register(IPluginRegistrationContext context) =>
        context.AddCommand<HelloCommand>();
}
```

```csharp
public sealed class HelloCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "hello",
        Summary = "Say hello.",
        Arguments = [new CommandArgument("name", Required: false)],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        context.Output.WriteSuccess($"Hello, {invocation.GetArgument(0) ?? "world"}!");
        return Task.FromResult(CommandResult.Ok());
    }
}
```

Build the solution; `Directory.Build.targets` stages the output to
`artifacts/plugins/<ProjectName>/`, and the host discovers it automatically. The same
folder layout is used by `scripts/publish.sh` in production.

Step-by-step guide, including workers, DI services, configuration and tests:
[docs/extending.md](docs/extending.md).

---

## Documentation

| Document | Contents |
| --- | --- |
| [docs/architecture.md](docs/architecture.md) | Layers, startup phases, command pipeline, plugin hosting, workers, threading |
| [docs/extending.md](docs/extending.md) | Adding commands, plugins, services, workers, options and tests |
| [docs/data-access.md](docs/data-access.md) | Stored-procedure contract, mappers, transactions, retries, errors, migrations |
| [docs/tui.md](docs/tui.md) | Rendering, input, themes, keys, accessibility, performance and limits |
| [docs/production-readiness.md](docs/production-readiness.md) | Gap analysis and a concrete go-live plan |
| [docs/commands.md](docs/commands.md) | Complete command reference |
| [docs/configuration.md](docs/configuration.md) | Every configuration key and environment variable |
| [docs/adr/](docs/adr/) | Architecture decision records |

---

## Scope and known limits

This repository is a **proof of concept** that is intentionally production-shaped, not a
finished product. Known limits, all addressed in the production plan:

- Authentication is delegated to SQL Server (Windows/Entra/SQL login); there is no
  application-level identity or authorization yet.
- Plugins are trusted code. The load context isolates dependencies, not security.
- Wide-character (CJK/emoji) and combining-mark widths are not measured; the TUI assumes
  one cell per `char`.
- Migrations are idempotent scripts, not a versioned migration runner.
- The in-memory repository is for demos and tests; it has no durability or concurrency
  guarantees beyond a process-local lock.
- No telemetry exporter is wired; structured logs go to a daily file and stderr.

See [docs/production-readiness.md](docs/production-readiness.md) for the prioritized
roadmap from POC to production.
