# Extending ConsoleForge

There are three ways to add behavior:

1. a **built-in command** in `ConsoleForge.App` (small, host-level features),
2. a **plugin** with commands and/or workers (features that can ship independently),
3. a **plain library** referenced by the host or a plugin (domain/services only).

Prefer a plugin for anything that could be enabled, disabled or deployed separately.
Prefer a built-in command only for host fundamentals such as help, version or database
bootstrap.

---

## 1. Add a built-in command

1. Create a class implementing `ICommand` in `src/ConsoleForge.App/Commands/`.
2. Declare its `CommandDescriptor` (name, aliases, summary, arguments, options, examples).
3. Return a `CommandResult`; write through `context.Output`.
4. Register it in `ConsoleForgeApplication.RegisterBuiltInCommands`.

```csharp
public sealed class PingCommand : ICommand
{
    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "ping",
        Summary = "Print pong.",
        Examples = ["ping"],
    };

    public Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        context.Output.WriteLine("pong");
        return Task.FromResult(CommandResult.Ok());
    }
}
```

```csharp
services.AddSingleton<ICommand, PingCommand>();
```

Build and run `consoleforge help ping`. No other registration is needed: help,
completion and the registry read the descriptor.

### Command design rules

- **One responsibility per command.** A command is an adapter: parse, call a service, render.
- **No console access.** Never call `Console.WriteLine`, `Console.ReadKey` or set colors.
  Use `IOutput`; the TUI needs to queue and style it.
- **No process exits.** Return `CommandResult`; the host owns the exit code.
- **Validate early and cheaply.** Bad arguments should return `CommandResult.Usage` before
  any I/O or database call.
- **Honor the token.** Pass `cancellationToken` to every async call.
- **Stable JSON.** When `context.Output.JsonMode` is true, emit one JSON document and do not
  print tables or prose around it.
- **No hidden globals.** Depend on constructor-injected services, `ICommandContext` or
  `context.Configuration`.

### Multi-word commands and aliases

```csharp
Name = "customer list";
Aliases = ["customers", "customer ls"];
```

The parser resolves the longest matching verb path. Aliases appear in help and completion.
A collision with any other command fails startup.

---

## 2. Create a plugin

### 2.1 Project

Create `plugins/ConsoleForge.Plugins.Acme/ConsoleForge.Plugins.Acme.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <RootNamespace>ConsoleForge.Plugins.Acme</RootNamespace>
    <AssemblyName>ConsoleForge.Plugins.Acme</AssemblyName>
    <IsPlugin>true</IsPlugin>
  </PropertyGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\src\ConsoleForge.Contracts\ConsoleForge.Contracts.csproj" />
    <!-- Only if the plugin uses the data layer: -->
    <!-- <ProjectReference Include="..\..\src\ConsoleForge.Data\ConsoleForge.Data.csproj" /> -->
  </ItemGroup>

  <ItemGroup>
    <None Update="plugin.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

`<IsPlugin>true</IsPlugin>` triggers staging into
`artifacts/plugins/ConsoleForge.Plugins.Acme/` after every build. Add the project to
`ConsoleForge.slnx`; to make a normal `dotnet build` of the host build plugins too, add a
build-order reference to the host:

```xml
<ProjectReference Include="..\..\plugins\ConsoleForge.Plugins.Acme\ConsoleForge.Plugins.Acme.csproj"
                  ReferenceOutputAssembly="false"
                  Private="false" />
```

`ReferenceOutputAssembly=false` means the host does **not** link the plugin. Discovery is
always runtime folder scanning.

### 2.2 Manifest

`plugin.json`:

```json
{
  "id": "acme",
  "name": "Acme Tools",
  "version": "1.0.0",
  "description": "Example plugin.",
  "entryAssembly": "ConsoleForge.Plugins.Acme.dll",
  "minimumHostVersion": "0.1.0",
  "contractVersion": "1.0",
  "enabled": true
}
```

- `id` must be globally unique and stable; it is the key for disabling and diagnostics.
- `entryAssembly` is optional if the DLL name equals the folder name; set it when it does not.
- `minimumHostVersion` is checked against the host assembly version and produces a
  `Failed` plugin (or aborts startup with `--strict-plugins`).
- `contractVersion` is the plugin contract version the plugin was compiled against
  (`ConsoleForge.Contracts.Plugins.PluginContract.CurrentVersion`). The host accepts the
  same major version and an equal or older minor version, and rejects the plugin at load
  time otherwise, so a plugin built for a newer contract never fails later on invocation.
  It is optional for legacy plugins; absent means "assume the host's current version".
- `enabled: false` ships the plugin disabled without deleting it.

A folder that contains assemblies but no `plugin.json` is reported as a failed plugin
(`Missing plugin.json manifest`) instead of being silently ignored.

### 2.3 Module

```csharp
using ConsoleForge.Contracts.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace ConsoleForge.Plugins.Acme;

public sealed class AcmePlugin : IPluginModule
{
    public PluginDescriptor Descriptor { get; } = new()
    {
        Id = "acme",
        Name = "Acme Tools",
        Description = "Example commands and a worker.",
        Version = new Version(1, 0, 0),
    };

    public void Register(IPluginRegistrationContext context)
    {
        context.Services.AddSingleton<AcmeClient>();
        context.AddCommand<AcmeStatusCommand>();
        context.AddWorker<AcmeSyncWorker>();
    }
}
```

The host instantiates **every** public, non-abstract, parameterless `IPluginModule` in the
assembly. Registration order across modules is reflection order; do not depend on it.
Registrations are committed only after all modules in the plugin succeed.

### 2.4 Command

```csharp
public sealed class AcmeStatusCommand : ICommand
{
    private readonly AcmeClient _client;

    public AcmeStatusCommand(AcmeClient client) => _client = client;

    public CommandDescriptor Descriptor { get; } = new()
    {
        Name = "acme status",
        Summary = "Show Acme connection status.",
        Options = [new CommandOption("verbose", "v", "Include latency.")],
        Examples = ["acme status"],
    };

    public async Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        var status = await _client.GetStatusAsync(cancellationToken);
        context.Output.WriteSuccess($"Acme: {status.State}");

        if (invocation.GetFlag("verbose"))
        {
            context.Output.WriteLine($"Latency: {status.Latency.TotalMilliseconds:0} ms");
        }

        return CommandResult.Ok();
    }
}
```

### 2.5 Worker

```csharp
public sealed class AcmeSyncWorker : IBackgroundWorker
{
    private readonly AcmeClient _client;

    public AcmeSyncWorker(AcmeClient client) => _client = client;

    public string Name => "acme-sync";
    public string Description => "Synchronizes records with Acme.";

    public async Task RunAsync(IWorkerContext context, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);

            var count = await _client.SyncAsync(cancellationToken);
            context.ReportProgress($"{count} record(s) synchronized");
            context.Logger.LogInformation("Synchronized {Count} record(s).", count);
        }
    }
}
```

Run it with:

```bash
consoleforge --with-workers sleep 10
# or in the shell:
worker start acme-sync
worker list
```

### 2.6 Configuration

Give the plugin its own section to avoid collisions:

```json
{
  "ConsoleForge": {
    "Plugins": {
      "Acme": {
        "BaseUrl": "https://acme.example",
        "SyncSeconds": 30
      }
    }
  }
}
```

Plugins receive `context.Configuration` (`IConfiguration` from abstractions) and the
`IConfiguration` registered in DI. Parse explicitly; this keeps the plugin free of the
Binder package:

```csharp
var seconds = int.TryParse(
    configuration["ConsoleForge:Plugins:Acme:SyncSeconds"], out var value)
    ? Math.Clamp(value, 5, 3600)
    : 30;
```

### 2.7 Dependencies

- `ConsoleForge.*` contract assemblies always bind to the host copies; keep the
  `ProjectReference` so type identity matches.
- `System.*` and `Microsoft.*` assemblies bind to the host copy when the host ships that
  assembly, so shared types such as `ILogger`, `IConfiguration` and `SqlConnection` are
  never duplicated.
- A plugin may also ship its own `System.*`/`Microsoft.*` dependency (for example
  `Microsoft.Data.Sqlite` or `System.Drawing.Common`) that the host does not ship; it is
  loaded from the plugin folder.
- Other private third-party dependencies are copied to the plugin folder and loaded from
  the plugin's own `AssemblyDependencyResolver` context, so version conflicts between
  plugins are isolated.
- **Never** ship a second copy of `ConsoleForge.Contracts` or `ConsoleForge.Data` inside a
  plugin under a different identity; keep the `ProjectReference` so type identity matches.
- If a plugin needs a native library, include it for the correct RID and verify
  `ResolveUnmanagedDll` works on every target platform.

### 2.8 Staging and publishing

Development: `dotnet build ConsoleForge.slnx` stages automatically.

Production: `scripts/publish.sh` publishes the host and every plugin, then copies plugin
outputs into `dist/plugins/<project>/`. The host discovers `dist/plugins` because it looks
next to its executable.

Deployment checklist for a plugin:

- [ ] `plugin.json` id/version are correct and unique.
- [ ] `minimumHostVersion` matches the contracts it was compiled against.
- [ ] `contractVersion` matches the host contract version (`1.0` for this release).
- [ ] All runtime dependencies are in the plugin folder or intentionally shared.
- [ ] The plugin folder is the publish output and contains `plugin.json` (a folder with
      assemblies but no manifest is reported failed).
- [ ] The plugin loads with `--strict-plugins`.
- [ ] Commands appear in `commands` and `plugins` shows `loaded`.
- [ ] No console access, process exits or static mutable state.
- [ ] Cancellation and error paths are tested.

---

## 3. Add a service to the host

For host-level services (used by built-in commands), register in
`ConsoleForgeApplication.RegisterCoreServices`:

```csharp
services.AddSingleton<IClock, SystemClock>();
```

For plugin services, register through `context.Services`. Both are singleton by default in
this POC; if you introduce scoped services, enable scope validation and create a scope per
command. The current commands are stateless, so singleton is deliberate.

---

## 4. Options and argument conventions

| Need | Representation |
| --- | --- |
| Required positional | `new CommandArgument("id", "Customer GUID.")` |
| Optional positional | `Required: false` |
| Switch | `new CommandOption("yes", "y", "Confirm.")` |
| Value | `new CommandOption("limit", "n", "Max rows.", RequiresValue: true)` |
| Repeatable value | `..., RequiresValue: true, Repeatable: true)` |
| Explicit false | user writes `--yes=false`; `GetFlag` returns false |
| Inline value | `--limit=10` |
| End of options | `--` (everything after is positional) |

Naming:

- verbs are lower-case, space-separated, noun-first (`customer list`),
- long option names are lower-case kebab-case (`dry-run`),
- short names are a single character and only when obvious (`-n`, `-y`, `-v`),
- destructive commands require `--yes`,
- JSON output is requested with the global `--json` flag.

---

## 5. Output conventions

`IOutput` has semantic methods rather than colors:

```csharp
context.Output.WriteLine("text");                    // default
context.Output.WriteLine("text", OutputStyle.Muted); // metadata
context.Output.WriteSuccess("created");              // success
context.Output.WriteWarning("careful");              // warning (stderr in CLI)
context.Output.WriteError("failed");                 // error (stderr in CLI)
context.Output.WriteTable(table);                    // aligned table
context.Output.WriteJson(value);                     // one JSON document
```

Rules:

- Put machine-readable data in `WriteJson`, not in prose.
- Never embed ANSI escapes in text; the host owns styling.
- Keep table cells short; the CLI truncates, the TUI truncates with an ellipsis.
- Return `CommandResult.Ok("message")` for a short completion message the host can style;
  do not print it and return it (it would appear twice).

---

## 6. Testing a plugin

Test domain and repository logic directly. For commands, construct the command with fakes
and a fake `ICommandContext`:

```csharp
[TestMethod]
public async Task List_WritesEmptyMessage_WhenRepositoryIsEmpty()
{
    var output = new RecordingOutput();
    var context = new FakeContext(output);
    var command = new CustomerListCommand(new EmptyRepository());

    var result = await command.ExecuteAsync(
        FakeInvocation.For(command),
        context,
        CancellationToken.None);

    Assert.AreEqual(0, result.ExitCode);
    Assert.IsTrue(output.Lines.Any(line => line.Contains("No customers")));
}
```

Useful fakes:

- `IOutput`: record every call; assert JSON separately.
- `IConfiguration`: `new ConfigurationBuilder().AddInMemoryCollection(...).Build()`.
- `IStoredProcedureExecutor`: assert the procedure name and parameter specs, return canned
  rows. This is the highest-value data-layer test and needs no server.
- `IWorkerMonitor`: return snapshots and record start/stop calls.

Integration tests should run the real stored procedures against a disposable container
(see `docker-compose.yml`) and reset with `db reset --yes`. Never point CI at a shared
developer database.

---

## 7. Versioning rules

- `ConsoleForge.Contracts` is the compatibility boundary. Adding members to a contract
  interface is a breaking change for existing plugins.
- Add new capabilities through new interfaces or optional methods on concrete types, not by
  extending `ICommand` or `IOutput`.
- Bump the host assembly version when contracts change and set
  `minimumHostVersion` in plugins accordingly.
- Keep plugin ids stable; changing an id looks like a new plugin to operators.
- Treat command names as public API: scripts depend on them. Rename via a new command and
  keep the old one as an alias for at least one minor release.

---

## 8. Troubleshooting

| Symptom | Cause / fix |
| --- | --- |
| Plugin shows `failed` | Check `plugins` detail and the log file. Common: missing dependency, wrong `entryAssembly`, no `IPluginModule`, version mismatch. |
| Commands missing | Plugin folder not discovered. Run `plugins`; check `--plugin-dir` and `ConsoleForge:Plugins:Paths`. |
| `TypeLoadException` for a contract type | Plugin references a different `ConsoleForge.Contracts` build. Rebuild against the host's version. |
| Command conflict at startup | Two commands claim the same name/alias. Rename one or use a namespace-style prefix. |
| Worker does nothing | `worker list` state? In CLI, pass `--with-workers`. In the shell, `worker start <name>` or enable auto-start. |
| Terminal is garbled after a crash | The alternate screen was not restored. Run `reset` (Unix) or close/reopen the tab. |
| No plugin log output | Logs go to the daily file; stderr logging is warnings/errors only in CLI mode. |
