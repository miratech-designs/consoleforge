# Architecture

ConsoleForge is a modular monolith with a deliberately small core:

```text
                        ┌──────────────────────────────────────────────┐
                        │              ConsoleForge.App                │
                        │  Program → ConsoleForgeApplication           │
                        │  bootstrap · configuration · DI · plugins    │
                        │  CLI host · TUI host · worker supervisor     │
                        └───────────────┬──────────────────────────────┘
                                        │ depends on contracts only
             ┌──────────────────────────┼───────────────────────────┐
             │                          │                           │
   ┌─────────▼─────────┐      ┌─────────▼─────────┐       ┌─────────▼─────────┐
   │     Contracts     │◄─────┤       Tui         │       │      Data         │
   │ commands, output  │      │ ANSI engine,      │       │ ADO.NET executor, │
   │ plugins, workers  │      │ buffer, input     │       │ mappers, retry    │
   └─────────▲─────────┘      └───────────────────┘       └─────────▲─────────┘
             │                                                       │
   ┌─────────┴───────────────┐                          ┌────────────┴──────────┐
   │ Plugins.Diagnostics     │                          │ Plugins.Customers     │
   │ commands + heartbeat    │                          │ domain + repositories │
   └─────────────────────────┘                          └───────────────────────┘
```

Dependency rule: `Contracts` depends on nothing but Microsoft abstractions. `Tui` and
`Data` depend on `Contracts`. `App` depends on all three. Plugins depend on `Contracts`
(and optionally `Data`), never on `App`. The host never links plugin assemblies.

---

## 1. Project responsibilities

| Project | Owns | Must not own |
| --- | --- | --- |
| `ConsoleForge.Contracts` | Command metadata/invocation/result, `IOutput`, `Table`, plugin and worker contracts, CLI parser, `AppInfo` | Console I/O, SQL, DI container construction |
| `ConsoleForge.Data` | `SqlServerOptions`, connection factory, stored-procedure executor, row mappers, retry policy, error translation, script runner, database admin | Business entities, command output formatting |
| `ConsoleForge.Tui` | ANSI terminal driver, screen buffer, wrapping, input line, scrollback, table/status widgets, themes | Command dispatch, configuration |
| `ConsoleForge.App` | Composition root, configuration, logging providers, plugin loader, command registry, built-in commands, CLI and TUI hosts, worker supervision | Business rules, SQL text |
| Plugins | Business/domain logic, their commands, repositories, workers and services | Host startup, direct console access |

This split makes the command surface testable without a terminal and the TUI testable
without a command. `IOutput` is the seam: `ConsoleOutput` for one-shot runs,
`TuiOutput` for the shell.

---

## 2. Startup phases

`ConsoleForgeApplication.RunAsync` is the only entry point. Startup is ordered so every
failure is reported before a terminal is taken over.

### Phase 1 — bootstrap options

`BootstrapOptions.Parse` recognizes only what is needed before configuration exists:
`--config`, `--connection`, `--plugin-dir`, `--no-color`, `--ascii`, `--json`,
`--verbose`, `--with-workers`, `--strict-plugins`, `--version`, `--help`.

Unknown options are left untouched for the command parser, which can report them with the
correct command context. `--version` exits immediately without loading plugins.

### Phase 2 — configuration and logging

`ConfigurationBuilder` layers appsettings, environment file, user secrets (Development),
`CONSOLEFORGE_*` environment variables, an optional `--config` file and explicit
overrides. `SqlServerOptions` is bound from `ConsoleForge:Data`; the connection string
comes from `ConnectionStrings:ConsoleForge` (or `--connection`).

The `LoggerFactory` is created **before** DI because the plugin loader needs a logger while
the container is still a `ServiceCollection`. Providers:

- `FileLoggerProvider`: one daily auto-flushed file under the data directory.
- `StderrLoggerProvider`: warnings/errors only, CLI mode only.

Interactive mode suppresses stderr logging so log lines can never corrupt the screen.

### Phase 3 — plugin discovery and registration

`PluginLoader`:

1. resolves roots (CLI `--plugin-dir`, config paths, `<appbase>/plugins`, then walks parents
   for `artifacts/plugins`; relative paths resolve against the working directory),
2. enumerates folders containing `plugin.json` and reports folders that contain assemblies
   but no manifest,
3. validates id/version/host compatibility/contract compatibility/disabled state,
4. creates one collectible-disabled `AssemblyLoadContext` per plugin,
5. instantiates every public parameterless `IPluginModule`,
6. collects registrations with `PluginRegistrationContext`,
7. **commits only after every module succeeds**.

A failed plugin leaves no commands or services behind. With `--strict-plugins` a failure
aborts startup with exit code `3`; otherwise it is reported by `plugins` and the shell
header.

### Phase 4 — provider and host

The provider is built once. Then:

1. `CommandRegistry.Initialize` materializes every `ICommand`, sorts them by name and
   rejects duplicate verbs.
2. `CommandLineParser` is constructed from the final command set.
3. The host chooses:
   - **interactive** when the command line is empty, stdout is the real console and
     neither input nor output is redirected;
   - **one-shot** otherwise.

The interactive decision is deliberately conservative: scripts, CI and pipes can never
accidentally enter an alternate screen.

---

## 3. Command pipeline

```text
process args ──► BootstrapOptions ──► CommandLineParser ──► ParsedCommandLine
                                                               │
                        ┌──────────────────────────────────────┤
                        │ --help?                              │
                        ▼                                      ▼
                HelpFormatter                     CommandDispatcher.ExecuteAsync
                                                               │
                                          ┌────────────────────┴────────────────────┐
                                          │                                        │
                                    command result                        infrastructure mapping
                                          │                                        │
                                          ▼                                        ▼
                             IOutput (CLI or TUI sink)                  exit code + message
```

Key properties:

- **Metadata is declarative.** `CommandDescriptor` owns name, aliases, summary,
  description, arguments, options and examples. Help, completion and validation all read
  the same object; they cannot drift.
- **Multi-word verbs.** `customer list` is a single command name. The parser resolves the
  longest matching verb path, so future commands such as `customer list archived` remain
  possible without ambiguity.
- **Options are typed by contract.** Values arrive as strings; commands use
  `GetIntOption`, `GetFlag`, `GetOptionValues` or parse explicitly. `--flag=false` is
  supported for scripting.
- **Commands are singletons.** Commands must be stateless or synchronize their own state;
  per-invocation state belongs in locals. This matches DI singleton registration and keeps
  startup cheap.
- **Results are data.** `CommandResult` carries an exit code and optional message. The
  dispatcher translates infrastructure exceptions:
  - `DatabaseUnavailableException` → `3`
  - `DataValidationException` → `2`
  - other `DataAccessException` → `1`
  - cancellation → `130`
  - anything else → `1`

### Registry conflicts

`CommandRegistry.Initialize` builds a verb → command map and throws if two commands claim
the same name or alias. This is intentionally a startup failure, not a first-use failure:
a plugin that collides with the host cannot create a nondeterministic command surface.

---

## 4. Plugin model

### Contract

```csharp
public interface IPluginModule
{
    PluginDescriptor Descriptor { get; }
    void Register(IPluginRegistrationContext context);
}
```

`IPluginRegistrationContext` exposes the `IServiceCollection` and helper methods
`AddCommand<T>()` / `AddWorker<T>()`. It never exposes the built `IServiceProvider`, so
plugins cannot resolve services while the container is incomplete.

### Manifest

```json
{
  "id": "customers",
  "name": "ConsoleForge Customers",
  "version": "0.1.0",
  "entryAssembly": "ConsoleForge.Plugins.Customers.dll",
  "minimumHostVersion": "0.1.0",
  "enabled": true
}
```

`id` is unique (first one wins; duplicates fail), `version` is informational,
`minimumHostVersion` is enforced against the host assembly version, and `enabled` allows a
plugin to ship disabled by default. Configuration can disable by id without editing files.

### Load context

Each plugin loads into its own `AssemblyLoadContext`:

- `ConsoleForge.Contracts`, `ConsoleForge.Data`, `ConsoleForge.Tui`, `ConsoleForge.App`
  always bind to the **host** copies. Types are shared, so `ICommand` has one identity.
- `System.*` and `Microsoft.*` assemblies bind to the host copy when the host ships them,
  so `ILogger`, `IConfiguration` and `SqlConnection` are not duplicated. When the host does
  not ship the assembly, the plugin's own copy is loaded from its folder (for example
  `Microsoft.Data.Sqlite` or `System.Drawing.Common`).
- Anything else resolves through the plugin's `deps.json` or its own folder, so two plugins
  can use different versions of a private library.
- Contexts are non-collectible. Unloading a plugin with live singletons is unsafe; a
  production hot-reload design should run plugins in separate processes or implement
  coordinated unload, as described in the production plan.

### Discovery order

1. `--plugin-dir` arguments (highest priority, repeatable)
2. `ConsoleForge:Plugins:Paths`
3. `<application base>/plugins`
4. the nearest `artifacts/plugins` found by walking up from the application base, but only
   when `<application base>/plugins` contains no plugins

Relative paths in 1 and 2 resolve against the process working directory; absolute paths and
`~` are used as given. Missing directories are ignored. The same code path therefore works
for `dotnet run`, `dotnet publish`, a `dotnet tool` install and a container image. The
fallback exists so a developer build (`bin/...`, which has no `plugins` folder) picks up the
staged plugins, while a published layout next to the repository cannot load the same plugin
twice.

A folder directly under a plugin root that contains assemblies but no `plugin.json` is
reported as a failed plugin instead of being skipped silently.

### Staging

`Directory.Build.targets` copies a plugin's full output to
`artifacts/plugins/<ProjectName>/` after every build when `<IsPlugin>true</IsPlugin>`.
`scripts/publish.sh` produces the same layout under `dist/plugins/`. Discovery has no
plugin-id special cases; the only layout rule is that a plugin folder sits under a
discovery root.

---

## 5. Background workers

`IBackgroundWorker` is intentionally small:

```csharp
Task RunAsync(IWorkerContext context, CancellationToken cancellationToken);
```

`WorkerHost` is the supervisor and implements `IWorkerMonitor` for commands and the status
bar. It is **not** an `IHostedService`: one-shot CLI runs usually never start workers, and
keeping supervision explicit avoids a second lifecycle competing with the TUI loop.

Responsibilities:

- lazily materialize workers from DI,
- start one or all workers,
- stop/restart by name,
- catch faults and restart with linear backoff (`2s`, `4s`, … capped at 30s) up to
  `ConsoleForge:Workers:MaxRestartAttempts`,
- expose `WorkerSnapshot` (state, heartbeat, last message, restart count, last error),
- cancel and await all workers during shutdown with a 5-second cap.

Workers must:

- honour cancellation promptly (`Task.Delay(..., token)` rather than `Thread.Sleep`),
- tolerate the absence of a UI; `IOutput` is available but may be a queue,
- report progress with `context.ReportProgress` for the status bar,
- be idempotent on restart, or explicitly document why not.

`--with-workers` starts all workers for a one-shot command. The shell starts them when
`ConsoleForge:Workers:AutoStart` is true, or on `worker start <name>`.

---

## 6. TUI architecture

```text
 InputReader thread ──Channel──► InteractiveShell loop ──► ScreenBuffer
                                      ▲                        │
                                      │                        ▼
                              TuiOutput queue            Terminal.Render
                            (commands/workers)          (ANSI cell diff)
```

- **One owner of the terminal.** Only `Terminal` writes escape sequences.
- **Commands never block the UI.** A submitted command runs as a task; the loop keeps
  redrawing at 80–150 ms while it runs. Ctrl+C cancels the command token, not the host.
- **Output is queued.** `TuiOutput` implements `IOutput` over a concurrent queue; workers
  and command tasks enqueue text, tables and clear requests. The UI thread drains the queue
  during the frame, so terminal writes are single-threaded.
- **Diffed rendering.** `ScreenBuffer` is a frame of `Cell` values (character + style).
  `Terminal.Render` compares it with the previous frame and emits cursor moves and SGR only
  for changed cells. Idle frames emit nothing.
- **Resize is handled every frame.** The shell compares `Console.WindowWidth/Height` with
  the buffer size and reallocates; scrollback re-wraps lazily only when width changes.
- **Themes are data.** `TuiTheme` maps semantic roles (heading, muted, error, status bar,
  border, …). `TuiTheme.Mono` provides a no-color ASCII fallback for CI, screen readers and
  legacy consoles.

Details, key bindings and limits: [tui.md](tui.md).

---

## 7. Data layer

The executor is the only component that touches ADO.NET:

```text
command / repository
        │  StoredProcedureCall + IRowMapper<T> / output parameter name
        ▼
IStoredProcedureExecutor ──► SqlRetryPolicy ──► SqlConnection (pooled)
        │
        └──► SqlServerExceptionTranslator ──► DataAccessException hierarchy
```

- `StoredProcedureCall` validates procedure and parameter names, forbids duplicate
  parameters and normalizes output parameters.
- `SqlParameterSpec` factories encode SQL types explicitly; there is no value-sniffing.
- `IRowMapper<T>` is a hand-written class per result shape; columns are read by name.
- `IStoredProcedureSession` shares one connection and optional transaction across several
  calls; retries are disabled inside a transaction because replay is unsafe.
- `ISqlConnectionFactory.Describe()` prints a sanitized target for `config` and `db check`.
- `SqlScriptRunner` executes `GO`-separated batches for local bootstrap. Production should
  use a real migration tool.

The only intentional SQL text in C# is database-level DDL (`CREATE/DROP DATABASE`,
`DB_ID`) in `SqlServerDatabaseAdmin`, which cannot be parameterized or placed inside the
database being created. Identifiers are validated against an allow-list and quoted.

Details: [data-access.md](data-access.md).

---

## 8. Configuration and logging

Configuration is an `IConfiguration` singleton; commands receive it through
`ICommandContext`. Plugins can bind their own section without host involvement:

```csharp
var seconds = int.TryParse(
    context.Configuration["ConsoleForge:Plugins:Acme:IntervalSeconds"], out var value)
    ? value
    : 30;
```

Prefer explicit parsing in plugins so they do not need the Binder package. The host uses
`Get<T>()`/`GetValue()` because `Microsoft.Extensions.Hosting` already supplies the binder.

Logging is deliberately dependency-free: a daily file provider plus optional stderr.
Production should add OpenTelemetry exporters and structured sinks; the provider interface
is the seam.

---

## 9. Threading and lifetime

| Component | Thread | Notes |
| --- | --- | --- |
| CLI host | main thread | Executes one command; optional workers |
| Interactive shell | main thread | Draw loop, input handling, command completion |
| InputReader | dedicated thread | `Console.ReadKey` is blocking; publishes to a channel |
| Command tasks | thread pool | One at a time per shell; cancellable |
| Workers | thread pool | Supervised tasks; cancellable |
| TuiOutput | any thread | Concurrent queue; UI drains |
| File logger | any thread | Locked `StreamWriter`, auto-flush |

Shutdown order in the shell: cancel the running command → save history → dispose input →
restore the terminal → dispose provider (which stops workers). In CLI mode: dispose workers
→ dispose provider → dispose logger factory.

---

## 10. Testing strategy

- **Contracts tests** exercise the parser, option semantics, table construction and exit
  codes without any I/O.
- **Data tests** cover the script splitter, identifier allow-lists, parameter validation and
  option defaults. The executor itself is interface-driven; a fake
  `IStoredProcedureExecutor` is enough for repository tests.
- **TUI tests** drive `ScreenBuffer`, wrapping, the input line, scrollback and table
  rendering as pure functions.
- **Integration** (recommended next step) runs against a disposable SQL Server container,
  applies `db/*.sql`, and asserts stored-procedure contracts per command.

No test starts a real terminal, opens a socket or needs a database. That is intentional:
the interesting logic is behind interfaces.

---

## 11. Extension seams

| Seam | Use it for |
| --- | --- |
| `ICommand` + `CommandDescriptor` | New commands anywhere in the tree |
| `IPluginModule` | Shipping commands/services/workers as a unit |
| `IPluginRegistrationContext.Services` | Plugin-private services, options, repositories |
| `IOutput` | Alternate front ends (JSON, tests, web socket) |
| `IRowMapper<T>` | New result shapes without reflection |
| `ISqlConnectionFactory` | Managed Identity, Key Vault, custom credential providers |
| `IBackgroundWorker` / `IWorkerMonitor` | Scheduled/background work and its control surface |
| `TuiTheme` / `TuiGlyphs` | Branding, accessibility and ASCII fallback |
| `ILoggerProvider` | Additional sinks without touching call sites |

The rule for keeping the host stable: add capabilities behind these interfaces, not by
special-casing a plugin inside `ConsoleForge.App`.
