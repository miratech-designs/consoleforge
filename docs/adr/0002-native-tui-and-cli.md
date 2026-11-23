# ADR 0002: Native TUI engine and declarative CLI parser

- Status: Accepted
- Date: 2026-11-22

## Context

The application must support both command-line and interactive terminal modes. Third-party
TUI and CLI frameworks would add dependencies, hide terminal behavior and complicate
headless testing. ANSI/VT is available on modern macOS, Linux and Windows Terminal.

## Decision

- Implement the TUI from scratch in `ConsoleForge.Tui`: `ScreenBuffer`, diffing `Terminal`,
  `InputReader`, `InputLine`, `ScrollbackBuffer`, table/status widgets and themes.
- Use `Console.ReadKey` for portable key decoding; P/Invoke only to enable Windows VT
  processing.
- Implement a declarative command model and a two-phase parser in `ConsoleForge.Contracts`:
  metadata owns verbs, aliases, arguments, options and examples; help, completion and
  validation read the same metadata.
- Keep commands terminal-agnostic behind `IOutput`; the CLI uses `ConsoleOutput`, the shell
  uses a queued `TuiOutput`.

## Consequences

- Every rendering and input decision is inspectable and testable without a terminal.
- No framework dictates a layout or component model; the host can add panes later.
- The parser supports multi-word verbs and global options without ambiguity.
- We own the edge cases: Unicode width, accessibility, mouse support and terminal quirks are
  future work (documented in `docs/tui.md` and the production plan).
