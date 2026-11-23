# ADR 0004: In-process plugin architecture

- Status: Accepted
- Date: 2026-11-22

## Context

Sub-projects must be loadable as plugins that add commands, workers and services without
recompiling the host. The plugins in scope are first-party and trusted.

## Decision

- A plugin is a class library with `<IsPlugin>true</IsPlugin>`, a `plugin.json` manifest and
  one or more `IPluginModule` implementations.
- The host discovers folders, validates the manifest, instantiates public parameterless
  modules and calls `Register(IPluginRegistrationContext)` before building the service
  provider.
- Each plugin gets a private staging `IServiceCollection`. All modules must succeed before
  the staged descriptors are copied to the host, so a failing plugin contributes nothing.
- Each plugin loads in its own `AssemblyLoadContext`. Contract/infrastructure and
  `System.*`/`Microsoft.*` assemblies bind to the host; private dependencies resolve from
  the plugin folder.
- `Directory.Build.targets` stages plugin output to `artifacts/plugins/<ProjectName>/`;
  publishing uses the same folder layout.

## Consequences

- The host never references plugin assemblies; discovery is identical in development and
  production.
- Startup is deterministic: command conflicts and bad registrations fail before the
  container exists.
- Load contexts are non-collectible; hot unload or untrusted isolation needs a separate
  process and an RPC boundary. That is an explicit production decision, not a hidden gap.
- Plugin dependencies can be versioned independently, at the cost of more folders to deploy.
