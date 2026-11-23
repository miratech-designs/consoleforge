# Terminal UI

ConsoleForge's interactive mode is a small, first-party TUI engine. There is no
`Terminal.Gui`, `Spectre.Console`, `gui.cs` or curses dependency: the terminal driver is
around 900 lines of C# and every rendering decision is visible in this repository.

Run it in a real terminal:

```bash
dotnet run --project src/ConsoleForge.App
```

The shell only starts when all of the following are true: no command tokens were supplied,
stdout is `Console.Out`, stdin and stdout are not redirected, `TERM` is not `dumb`, and JSON
mode/help were not requested. Pipes, CI and `dotnet test` therefore never enter the
alternate screen.

---

## 1. Screen model

```text
row 0                 header: app version, command count, plugin count, workers
rows 1 … H-3          scrollback or the help overlay
row H-2               input line (prompt, editor view, spinner while busy)
row H-1               status bar (status left, key hints right)
```

- `ScreenBuffer` is a `Width × Height` array of `Cell { char, Style }` values.
- Every frame starts from a clean buffer; views paint a complete frame.
- `Terminal.Render` compares the new buffer with the previous one and emits a cursor move
  and an SGR sequence only for changed cells. A static screen emits zero bytes.
- `Terminal` is the only type that writes ANSI sequences. Commands and workers never hold a
  terminal reference.

The alternate screen is entered with `?1049h`, the cursor is hidden and the screen cleared.
On exit the terminal writes `?1049l`, restores the cursor and resets SGR. Normal and
cancellation exits both go through the same `finally` block.

---

## 2. Rendering pipeline

```text
command task ──► TuiOutput queue ──┐
                                   ├──► shell loop ──► ScrollbackBuffer / TableRenderer
worker task  ──► TuiOutput queue ──┘                         │
                                                             ▼
                                                     ScreenBuffer
                                                             │
                                                             ▼
                                                   Terminal.Render (diff)
```

`TuiOutput` implements `IOutput` over a `ConcurrentQueue`. `Write` accumulates a partial
line; `WriteLine` commits it. At the end of a command the shell calls `FlushPartial` so text
written without a newline is not lost. Tables are queued as data and rendered on the UI
thread at the current width.

The shell runs one command at a time. A submitted command becomes a task; the loop keeps
redrawing every 80 ms while it runs, so the spinner, elapsed status and Ctrl+C remain
responsive. Ctrl+C cancels the command token, not the shell.

---

## 3. Input

`InputReader` runs `Console.ReadKey(intercept: true)` on a dedicated background thread and
publishes `ConsoleKeyInfo` values through an unbounded channel. This uses the platform's
portable key decoding instead of hand-written escape-sequence parsing, and keeps the UI
thread free of blocking reads.

`InputLine` is a single-line editor with the invariant `0 <= Cursor <= Text.Length`. It
handles horizontal scrolling so long commands stay usable in narrow terminals.

| Key | Action |
| --- | --- |
| `Enter` | Run the command |
| `Tab` | Complete a command, or cycle `--options` |
| `Shift+Tab` | Not bound (reserved) |
| `↑` / `↓` | History, or scroll the help overlay |
| `PgUp` / `PgDn` | Scroll output, or the help overlay |
| `Home` / `End` | Start / end of line |
| `←` / `→` | Move one character |
| `Alt+←` / `Alt+→` | Move one word |
| `Backspace` / `Delete` | Delete before / after the cursor |
| `Ctrl+A` / `Ctrl+E` | Start / end of line |
| `Ctrl+U` / `Ctrl+K` | Delete to start / end |
| `Ctrl+W` | Delete the previous word |
| `Ctrl+L` | Clear scrollback |
| `Ctrl+C` | Cancel the running command (or clear the line) |
| `Ctrl+Q`, `F10` | Quit |
| `F1` | Toggle the help overlay |
| `Esc` | Close help, or clear the line |

History is stored in `~/.consoleforge/history.txt` (or the configured data directory), one
command per line, capped by `ConsoleForge:Tui:HistorySize`. It is written on exit and is
best-effort only: history must never prevent a clean shutdown.

---

## 4. Completion

- With no space in the line, Tab completes from the registered command names, including
  multi-word names (`customer list`).
- After a command and a trailing space, Tab offers every long option (`--search`,
  `--limit`, …), including global options.
- Repeated Tab cycles through the candidate list; the status bar previews the first few.
- Completion reads the same `CommandDescriptor` objects that drive help, so a new plugin
  command gets completion automatically.

There is no file-path completion in the POC. It is a natural extension point: add a
candidate provider keyed by argument position instead of hard-coding paths in the shell.

---

## 5. Tables and text

`TableRenderer` renders a `Table` with box-drawing borders. Columns are measured from the
header and cell contents, capped at 60 characters each, then reduced proportionally until
the table fits the available width. Cells are truncated with an ellipsis, never wrapped,
because wrapped cells make a table hard to scan. Row values that exceed the width are
visible in full through JSON mode or `customer get`.

`TextWrap` wraps by character count and prefers the last space before the limit. It treats
`\n` as a hard break and expands tabs to spaces. Wide characters (CJK, emoji) and combining
marks currently occupy one cell per `char`; see the limits below.

---

## 6. Themes and glyphs

`TuiTheme` maps semantic roles (`Text`, `Muted`, `Accent`, `Success`, `Warning`, `Error`,
`Heading`, `Header`, `StatusBar`, `Border`, `Panel`, `Input`, …) to styles. Commands use
`OutputStyle`, never colors.

`TuiTheme.Dark` is the default true-color palette. `TuiTheme.Mono` uses attributes only and
the ASCII glyph set. Choose behavior explicitly:

```bash
consoleforge --no-color        # monochrome + ASCII
consoleforge --ascii           # ASCII glyphs, keep color
NO_COLOR=1 consoleforge        # standard no-color environment variable
```

`Terminal.DetectColorMode` also honours `COLORTERM` and `TERM` (`256color`), and
`ConsoleForge:Tui:ColorMode` accepts `Auto`, `None`, `Ansi16`, `Ansi256` or `TrueColor`.
Color is converted at render time, so a true-color palette can safely be used on a 16-color
terminal.

---

## 7. Resize and performance

- Every frame reads `Console.WindowWidth/Height`. A size change resizes the screen buffer;
  scrollback re-wraps lazily the next time it is drawn.
- Wrapped scrollback lines are cached per width; idle frames reuse the cache.
- Rendering is O(changed cells), not O(screen), after a resize.
- The output queue is drained on every frame, so a chatty worker cannot block the terminal.
- History, scrollback and the command list are bounded. The default scrollback is 5,000
  logical lines; each frame draws only the visible slice.
- A command that produces unbounded output should write through `IOutput` and check its
  cancellation token between batches; the shell does not paginate automatically.

The practical target is a 1,000-line result in under 100 ms on a modern laptop. The diff
renderer keeps an idle shell at effectively 0% CPU apart from one key read per 150 ms.

---

## 8. Help overlay

`F1` builds a styled help document from the command registry and plugin catalog and draws
it in a centered box. `Esc` or `F1` closes it. The overlay scrolls with `↑`/`↓` and
`PgUp`/`PgDn`; the underlying command loop is paused while it is open.

The overlay is intentionally read-only. A future version could make command rows selectable
and insert the selected command into the input line; the current POC keeps the input editor
single-purpose.

---

## 9. Accessibility and terminal compatibility

- `--no-color` / `NO_COLOR` gives a monochrome rendering with ASCII borders.
- No information is conveyed by color alone: status text includes `OK`, `x`, `Cancelled`
  and exit codes.
- The spinner is decorative; the command name is always shown next to it.
- Screen readers work best in `--no-color` mode and with a terminal that exposes the
  scrollback; the alternate screen itself is not accessible to all readers.
- Windows Terminal, iTerm2, macOS Terminal, GNOME Terminal, Konsole and tmux are the
  tested targets. Windows conhost needs the P/Invoke in `Terminal.EnableVt`; if it fails,
  the app still starts but colors may be ignored.
- If the process is killed with `SIGKILL`, the alternate screen cannot be restored. Use
  `reset` on Unix or open a new tab.

---

## 10. Known limits and extension points

| Limit | Effect | Suggested production fix |
| --- | --- | --- |
| One cell per `char` | CJK/emoji/combining marks misalign | Unicode width table (`wcwidth`) and grapheme clustering |
| No mouse | No click/selection | Enable SGR mouse reporting; map hit-testing to widgets |
| No split panes | One output stream | Add a layout tree and focus model |
| No file completion | Tab only knows commands/options | Pluggable completion providers |
| No syntax highlighting | Plain input text | Tokenize and style spans in `InputLine.GetView` |
| No persistent screen state | Every start is fresh | Save/restore scrollback, optional session log |
| No true inline images | Text only | Optional sixel/kitty protocol capability detection |
| Alt screen not screen-reader friendly | History hidden while running | Offer a `--no-alternate-screen` mode |

The seam for most of these is `ScreenBuffer` plus a widget abstraction: the input loop and
command execution model do not need to change to add panes or mouse support.

---

## 11. Testing the TUI

The test project exercises pure functions: `ScreenBuffer` clipping and diff primitives,
`TextWrap`, `InputLine`, `ScrollbackBuffer` and `TableRenderer`. No test opens a terminal or
depends on timing.

To test the shell end to end, drive it through a pseudo-terminal in CI. A minimal check is:

```bash
# macOS/Linux, with `script` available:
printf 'version\r' | script -q /dev/null dotnet run --project src/ConsoleForge.App
```

The shell's conservative interactive detection means redirected input normally runs
one-shot; use a PTY when you specifically need to verify the alternate-screen path.
