# From proof of concept to production

ConsoleForge is intentionally production-shaped: it separates host, contracts, data access,
TUI and plugins, and it has a working CLI/TUI, plugin loader, worker supervisor and SQL
Server data layer. It is not yet a production service. This document is the gap analysis and
the work plan to close it, in priority order.

The central principle is to keep the shape: new capabilities belong behind the existing
seams (`ICommand`, `IPluginModule`, `IStoredProcedureExecutor`, `IOutput`, `IWorkerMonitor`,
`ILoggerProvider`) rather than as special cases in the host.

---

## 1. Current state

| Area | POC today | Production requirement |
| --- | --- | --- |
| Host | Single process, CLI + interactive shell, stable exit codes | Signed package, service/agent modes, versioned deployment |
| Identity | SQL Server login or integrated auth | Entra ID/Managed Identity, app-level identity and authorization |
| Plugins | Trusted assemblies loaded in-process | Signed/allow-listed plugins, compatibility policy, isolation strategy |
| Data access | Stored procedures, explicit types and mappers, optimistic concurrency | Least-privilege roles, migrations, HA, backup/restore, partitioning |
| Resilience | Transient retries outside transactions | Timeouts, circuit breakers, idempotency, poison-message handling |
| Observability | Daily file + stderr, no metrics | Structured logs, OpenTelemetry metrics/traces, dashboards, alerts |
| Testing | 58 unit tests, no database integration test | Unit + contract + DB integration + smoke tests in CI |
| Security | Parameterized SQL, sanitized config, no secrets in logs | Threat model, dependency scanning, SBOM, hardening, audit |
| Packaging | `dotnet tool`/folder publish scripts | Immutable image + signed artifacts + rollback |
| Operations | Manual commands and scripts | Runbooks, health checks, dashboards, on-call rotation |

---

## 2. Prioritized roadmap

### Phase 0 — make the POC reproducible (1–2 days)

- [x] Deterministic build (`global.json`, central package versions, locked restore).
- [x] Unit tests for parser, data primitives and TUI.
- [x] Idempotent schema/procedure/seed scripts.
- [x] CI workflow that builds with warnings as errors and runs tests.
- [ ] Add `packages.lock.json` and `RestoreLockedMode=true` in CI.
- [ ] Add `dotnet format --verify-no-changes` and a license/SBOM scan.
- [ ] Publish a versioned artifact from CI and keep the last two versions for rollback.

**Acceptance:** a clean clone on macOS/Linux/Windows runs `dotnet build` and
`dotnet test --solution ConsoleForge.slnx` with no manual setup.

### Phase 1 — harden identity and data (1–2 weeks)

- [ ] Replace SQL passwords with `Authentication=Active Directory Default` or Managed
  Identity in Azure; use Windows integrated auth in a domain.
- [ ] Create a database role `consoleforge_app` with `EXECUTE` only on the application
  schema. The app must not be `db_owner`.
- [ ] Add an application identity (`IUserContext`) with tenant/role claims once there is a
  real user model. The POC has none.
- [ ] Add a versioned migration runner (DbUp, Flyway, SSDT or the DBA pipeline). Keep
  `db init` for local use only.
- [ ] Add integration tests against a disposable SQL Server container: schema, every
  procedure, error codes `50001`/`50002`/`50003`, optimistic concurrency, transaction rollback.
- [ ] Define backup/restore and retention. Test restore, not just backup.
- [ ] Add tenant isolation if multi-tenant: `TenantId` on every table and every procedure
  predicate; consider row-level security as defense in depth.

**Acceptance:** a clean environment can deploy the database and the application through
automation; the application login cannot read or write tables except through procedures; a
restore drill succeeds.

### Phase 2 — observability and operations (1 week)

- [ ] Replace the file logger with a structured sink (Serilog/OpenTelemetry) or add an
  exporter alongside it. Keep the file provider for local/debug use.
- [ ] Emit OpenTelemetry traces around command execution and SQL calls; add
  `ActivitySource` names and `db.statement`-free tags (procedure name, row count, elapsed).
- [ ] Export metrics: command count/duration/exit code, SQL retry count, worker state and
  restarts, queue depth, process memory.
- [ ] Add health checks: database ping, plugin catalog state, worker heartbeats. Expose them
  through `db check`, `plugins`, `worker list` and an optional HTTP endpoint if a daemon mode
  is added.
- [ ] Define SLOs (for example: 99.9% of `customer list` calls under 300 ms at p95) and
  alerts on error rate, retry rate, worker faults and log volume.
- [ ] Add request/correlation ids to every log line and command result.

**Acceptance:** an operator can answer "is it healthy, what changed, and which dependency is
slow?" from dashboards and logs without attaching a debugger.

### Phase 3 — resilience and correctness (1–2 weeks)

- [ ] Add a timeout budget per command, not only per SQL command. Cancel leftover work when
  the budget expires.
- [ ] Add circuit breaking for a persistently unavailable database. Fail fast with exit `3`
  and a clear retry-after message.
- [ ] Make every write idempotent at the API boundary (idempotency key or natural-key
  `MERGE`) before allowing automatic retries of that write.
- [ ] Add a transactional outbox for side effects (email, webhook, external sync). Never do
  network I/O inside a database transaction.
- [ ] Define poison-message handling for workers: max attempts, dead-letter table, operator
  visibility.
- [ ] Add a bounded import path: table-valued parameter or staging table + `SqlBulkCopy`.
  The per-row session is correct but does not scale to large files.
- [ ] Add property/fuzz tests for the CSV parser and the command tokenizer; test quoted
  commas, doubled quotes, blank lines and malformed rows.

**Acceptance:** the system behaves predictably when SQL Server is slow, deadlocked,
unavailable and recovering; no write is silently duplicated.

### Phase 4 — plugin governance (1 week)

- [ ] Decide the isolation model. In-process `AssemblyLoadContext` is fine for trusted
  first-party plugins; untrusted code needs a separate process and an RPC boundary.
- [ ] Sign plugin packages and verify signatures before load. Maintain an allow-list of ids
  and publishers.
- [ ] Enforce a contracts compatibility policy. `minimumHostVersion` is necessary but not
  sufficient; add an explicit `contractsVersion` and fail closed.
- [ ] Add a plugin lifecycle API: initialize, start, stop, drain, unload. The current load
  contexts are non-collectible by design.
- [ ] Add resource limits per plugin (CPU, memory, concurrent commands) if plugins are
  third-party.
- [ ] Add integration tests that build a sample plugin, stage it, load it, run its command
  and assert its worker lifecycle.

**Acceptance:** a plugin can be upgraded or disabled without rebuilding the host; a broken
plugin cannot crash the host or leave partial registrations.

### Phase 5 — product hardening and release (1–2 weeks)

- [ ] Threat model: command injection, plugin supply chain, secret exposure, PII in logs,
  path traversal in `customer import`, terminal escape injection from data.
- [ ] Sanitize control characters in all data rendered by the TUI and CLI. The current
  `ScreenBuffer.Sanitize` protects cells, but CLI text is not sanitized.
- [ ] Add dependency and container scanning (Dependabot/Renovate, `dotnet list package
  --vulnerable`, Trivy/Grype).
- [ ] Produce an SBOM and sign images/artifacts. Pin base images by digest.
- [ ] Add accessibility review: `--no-color`, screen-reader workflow, 80×24 layout, wide
  characters (currently one cell per `char`).
- [ ] Add a release checklist and rollback drill. Automate the migration step.
- [ ] Add load/soak tests for long-running shells and workers (24 h with a memory ceiling).

**Acceptance:** a release can be deployed, observed, rolled back and audited; known risks
have owners and mitigations.

---

## 3. Security checklist

- [ ] Least-privilege SQL login/role; no `db_owner` for the application.
- [ ] TLS (`Encrypt=True`) with certificate validation outside local containers.
- [ ] Secrets from a secret manager, never from Git or an image layer.
- [ ] Parameterized SQL only; no string concatenation of user input; identifiers validated.
- [ ] Plugin allow-list/signature policy; treat plugin code as privileged.
- [ ] Sanitize control characters and terminal escapes in displayed data.
- [ ] PII classification, minimization, retention and deletion procedures.
- [ ] Audit log for destructive commands (`db reset`, delete, import) with actor, time and
  target.
- [ ] Dependency scanning, SBOM and a patch SLA.
- [ ] File permissions on `~/.consoleforge` and log directories (history may contain
  sensitive command arguments).

The POC already has: no raw SQL in repositories, typed parameters, identifier allow-lists,
optimistic concurrency, sanitized connection descriptions, no secrets in `config`, and
non-collectible plugin load contexts. It does **not** have authentication/authorization,
plugin signing or control-character sanitization at the CLI boundary.

---

## 4. Reliability checklist

- [ ] Timeouts on every network and database call, with a command-level budget.
- [ ] Transient retries only where replay is safe; no retry inside a transaction.
- [ ] Circuit breaker and fail-fast behavior for a down database.
- [ ] Idempotent writes or an idempotency key.
- [ ] Outbox for external side effects; no network I/O in a transaction.
- [ ] Graceful shutdown: cancel commands, drain workers, flush logs, restore the terminal.
- [ ] Crash-only design: startup repairs incomplete state (SQL transactions already roll
  back; add a stale-job sweeper).
- [ ] Backups and a tested restore; define RPO/RTO.
- [ ] Capacity plan for connection pool size, worker count and command concurrency.
- [ ] Chaos drills: kill SQL Server, kill a worker, fill the disk, revoke a permission.

---

## 5. Observability checklist

- [ ] Structured logs with timestamp, level, category, correlation id, command, exit code,
  duration and (sanitized) target.
- [ ] Traces for command → executor → SQL procedure; no parameters or PII in span tags.
- [ ] Metrics for command duration/exit code, retry count, worker state/restarts, plugin load
  failures, queue depth and memory.
- [ ] Health endpoints/commands distinguish liveness (process), readiness (database and
  plugins) and dependency degradation.
- [ ] Dashboards and alerts owned by an on-call rotation with runbook links.
- [ ] Log retention and cost policy; redact secrets and personal data at the source.
- [ ] A `--verbose` path that is safe to ask a user for; never ask for a full connection
  string or a dump containing PII.

---

## 6. Packaging and deployment

### Options

| Mode | Use when | Notes |
| --- | --- | --- |
| Framework-dependent folder | Internal tooling on managed machines | Smallest artifact; requires .NET 10 runtime. |
| Self-contained single-file | Operator laptops, air-gapped hosts | Larger; verify native SQL client assets per RID. |
| `dotnet tool` | Developer install | Plugins must be deployed separately; `AppContext.BaseDirectory/plugins` is inside the tool store. |
| Container | Managed service or batch jobs | Immutable image, read-only root where possible, secret mount. |

`scripts/publish.sh` produces:

```text
dist/
  consoleforge                    host executable + dependencies
  db/                             schema, procedures, seed
  plugins/
    ConsoleForge.Plugins.Customers/
    ConsoleForge.Plugins.Diagnostics/
```

The host discovers `dist/plugins` next to the executable, so the same discovery code runs in
development and production. Do not copy plugin assemblies into the host folder; keep each
plugin in its own folder to preserve load-context isolation.

### Deployment sequence

1. Build and test in CI; sign the artifact; publish an SBOM.
2. Apply backward-compatible database migrations (expand).
3. Deploy the new host and plugins side by side; keep the previous version.
4. Run `db check` and `plugins` as a smoke test.
5. Shift traffic or hand over; watch error rate, latency and worker faults.
6. After the observation window, remove obsolete schema (contract) in a later release.

### Rollback

- Keep the previous artifact and its plugin set.
- Database changes must be backward compatible for at least one release. A destructive
  migration needs a documented point of no return.
- `db reset` is never part of a production rollback.

---

## 7. Testing strategy

| Layer | What to test | Where |
| --- | --- | --- |
| Unit | Parser, options, table, wrapping, input line, scrollback, parameter specs, script splitter, identifiers | `tests/` (existing) |
| Domain | Customer validation/normalization, CSV edge cases, status transitions | New plugin test project |
| Contract | Repository ↔ procedure: names, parameter order/types, result columns, error codes | Fake executor + DB integration |
| Integration | Schema/procedures/seed, concurrency, transaction rollback, retry behavior | Disposable SQL Server container |
| Host | Plugin load/failure/atomicity, command conflict, exit-code mapping, config precedence | Host integration tests with temp folders |
| TUI | Buffer diff, resize, completion, history, help overlay | Pure tests + PTY smoke |
| Non-functional | 24 h soak, large import, slow DB, disk full, signal handling | Scheduled pipeline |

Integration tests must use a fresh database per run and never a shared developer database.
Run them in CI behind a label or a separate job so the fast unit job stays quick.

---

## 8. Operations runbook (starter)

### "The command returns exit 3"

1. `consoleforge config` — is a connection string configured?
2. `consoleforge db check` — is the server/database reachable and is the ping procedure
   present?
3. Check SQL Server logs, firewall, DNS, TLS certificate and login permissions.
4. If the database is failing over, wait for the retry window; if it is down, fail fast and
   page the owner.

### "A plugin failed"

1. `consoleforge plugins` — read the detail and folder.
2. Check the plugin's `plugin.json` (`id`, `entryAssembly`, `minimumHostVersion`,
   `contractVersion`).
3. Check that all runtime dependencies are in the plugin folder and that the host contract
   version matches.
4. With `--strict-plugins`, startup intentionally fails; remove `--strict-plugins` only for
   diagnosis, not as a permanent workaround.
5. Roll back the plugin folder to the previous version.

### "The terminal is corrupted"

1. Exit normally (`Ctrl+Q`); the `finally` block restores the alternate screen.
2. If the process crashed, run `reset` (Unix) or open a new terminal tab.
3. Reproduce with `--no-color` and a minimal `TERM` to isolate a rendering bug.

### "A worker is restarting"

1. `worker list` — state, restart count, last error.
2. Check the log file for the exception and the worker's dependency.
3. Stop it (`worker stop <name>`) to protect the system, fix the cause, then restart.
4. If the restart budget is exhausted, the worker stays faulted; restart the host after the
   fix or call `worker restart` explicitly.

---

## 9. Go-live checklist

### Build and supply chain

- [ ] CI is green on the release commit; tests and integration tests pass.
- [ ] Version is bumped; changelog/release notes are written.
- [ ] Artifact is signed; SBOM and vulnerability scan are attached.
- [ ] Base image digest is pinned; dependencies are locked.

### Configuration and secrets

- [ ] Connection string comes from a secret manager; no secret in the artifact.
- [ ] `Encrypt=True` and certificate validation are enabled.
- [ ] Plugin paths and disabled ids are explicit.
- [ ] Data/log directories exist with correct ownership and permissions.
- [ ] `--strict-plugins` is used in production startup.

### Database

- [ ] Migrations are applied and recorded in the journal.
- [ ] Application role has `EXECUTE` only; no table DML.
- [ ] Backup/restore drill passed; RPO/RTO are documented.
- [ ] Concurrency and error-code contract tests passed.
- [ ] Indexes and query plans reviewed for expected volume.

### Operations

- [ ] Dashboards and alerts exist for error rate, latency, retries and worker faults.
- [ ] Runbook links are in the on-call documentation.
- [ ] Logs are centralized and redact secrets/PII.
- [ ] Rollback artifact and procedure are available.
- [ ] Smoke test (`db check`, `plugins`, `customer list`) passed after deploy.

---

## 10. Scope decisions to make explicit

1. **Is this a developer tool, an operator console, or a service?** The answer changes the
   identity model, packaging and observability requirements. The POC is shaped as a developer
   tool that can become an operator console.
2. **Are plugins trusted?** If yes, in-process load contexts are sufficient. If no, move
   plugins to a separate process before granting them data access.
3. **Is multi-tenancy required?** If yes, add `TenantId` and enforce it in every procedure
   from day one; retrofitting is expensive.
4. **What is the availability target?** A 99.9% target requires HA SQL, failover testing and
   a circuit breaker, not just retries.
5. **Where does PII live?** Customer names/emails are PII in the sample. Define retention,
   deletion and access logging before production data arrives.

---

## 11. Related decision records

- [ADR 0001: .NET 10 and `.slnx`](adr/0001-dotnet-10-slnx.md)
- [ADR 0002: Native TUI and CLI](adr/0002-native-tui-and-cli.md)
- [ADR 0003: Stored procedures, no ORM](adr/0003-stored-procedures-no-orm.md)
- [ADR 0004: Plugin architecture](adr/0004-plugin-architecture.md)
- [ADR 0005: Configuration and secrets](adr/0005-configuration-and-secrets.md)
- [ADR 0006: Worker supervision](adr/0006-worker-supervision.md)
