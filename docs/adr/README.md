# Architecture decision records

| ADR | Decision | Status |
| --- | --- | --- |
| [0001](0001-dotnet-10-slnx.md) | .NET 10 and the `.slnx` solution format | Accepted |
| [0002](0002-native-tui-and-cli.md) | Native TUI engine and declarative CLI parser | Accepted |
| [0003](0003-stored-procedures-no-orm.md) | Stored procedures only, no ORM | Accepted |
| [0004](0004-plugin-architecture.md) | In-process plugin architecture | Accepted |
| [0005](0005-configuration-and-secrets.md) | Layered configuration and secret handling | Accepted |
| [0006](0006-worker-supervision.md) | Explicit worker supervision | Accepted |

ADRs are immutable once accepted. To change a decision, add a new ADR that supersedes the
old one and update the affected code and documentation in the same change.
