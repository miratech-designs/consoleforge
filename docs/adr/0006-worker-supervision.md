# ADR 0006: Explicit worker supervision

- Status: Accepted
- Date: 2026-11-22

## Context

The host must support background workers that can be listed, started, stopped and restarted,
including in a one-shot CLI process that may never run them. `IHostedService` ties worker
startup to the generic host lifecycle and can start work before a command is ready.

## Decision

- Define `IBackgroundWorker` with a single cancellable `RunAsync(IWorkerContext, token)`.
- Supervise workers in `WorkerHost`, which is not an `IHostedService`. It lazily resolves
  workers, starts one or all, stops/restarts by name, catches faults, restarts with linear
  backoff up to `MaxRestartAttempts`, records heartbeats and exposes `WorkerSnapshot`.
- One-shot CLI starts workers only with `--with-workers`. The shell starts them when
  `ConsoleForge:Workers:AutoStart` is true or on `worker start <name>`.
- Workers report progress through `IWorkerContext` and must honour cancellation promptly.

## Consequences

- Worker lifecycle is explicit and testable; a one-shot command does not pay for workers it
  does not use.
- Commands and the status bar share one monitor (`IWorkerMonitor`).
- Workers are in-process and share the process lifetime. Durable queues, poison-message
  handling and cross-process workers are production follow-ups, not framework features.
