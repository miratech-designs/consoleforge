# ADR 0001: .NET 10 and the `.slnx` solution format

- Status: Accepted
- Date: 2026-11-22

## Context

The project must use the latest .NET and the latest solution format. Tooling should be
first-party and reproducible on macOS, Linux and Windows.

## Decision

- Target `net10.0` with `LangVersion=latest`, nullable reference types and implicit usings.
- Use `ConsoleForge.slnx` (the SDK 10 XML solution format) instead of a legacy `.sln`.
- Pin the SDK feature band in `global.json` with `rollForward=latestFeature`.
- Centralize package versions in `Directory.Packages.props`; no version attributes in
  project files.
- Keep the dependency surface to first-party Microsoft packages: `Microsoft.Extensions.*`,
  `Microsoft.Data.SqlClient` and MSTest.

## Consequences

- A compatible .NET 10 SDK is required; the SDK pin makes failures explicit.
- `.slnx` works with the current CLI and IDE tooling, but older tools cannot open it.
- Central versioning makes upgrades a single edit and prevents accidental drift.
- First-party-only keeps the supply chain small, but means writing the TUI, CLI parser and
  plugin loader ourselves (see ADR 0002 and 0004).
