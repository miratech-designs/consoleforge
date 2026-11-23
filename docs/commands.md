# Command reference

Every command is available in one-shot mode and in the interactive shell. The shell adds no
command-specific behavior: it parses the same tokens and runs the same `ICommand` object.

```bash
consoleforge <command> [options] [arguments]
consoleforge help <command>
```

Global options may appear before or after the command, unless noted otherwise.

| Option | Meaning |
| --- | --- |
| `--help`, `-h` | Show general help or help for the selected command. |
| `--json` | Emit JSON for commands that support it. |
| `--no-color` | Disable ANSI color and use ASCII glyphs. |
| `--verbose`, `-v` | Include diagnostics and stack traces on stderr. |
| `--plugin-dir <path>` | Add a plugin root. Repeatable. |
| `--config <file>` | Layer an additional JSON configuration file. |
| `--connection <string>` | Override the SQL Server connection string. |
| `--with-workers` | Start every registered worker for a one-shot command. |
| `--strict-plugins` | Fail startup if any plugin cannot load. |

Exit codes:

| Code | Meaning |
| --- | --- |
| `0` | Success |
| `1` | Command or unexpected failure |
| `2` | Usage error |
| `3` | Dependency unavailable (database/plugin requirement) |
| `130` | Cancelled |

`--json` output is one document on stdout. Human status/prose is suppressed for supported
commands; errors still go to stderr so scripts can separate streams.

---

## Host commands

### `help`

```bash
consoleforge help
consoleforge help customer
consoleforge help customer list
```

Without arguments, prints usage, the command table and global options. With a command or
group prefix, prints detailed help. A group such as `customer` lists every command whose
name starts with that prefix.

### `commands`

```bash
consoleforge commands
consoleforge commands --all
```

Prints every registered command and its summary. `--all` includes hidden commands (none in
the default plugin set).

### `version`

```bash
consoleforge version
consoleforge --json version
```

Shows application, .NET runtime, operating system, architecture and host mode. The JSON
shape includes an `interactive` boolean.

### `config`

```bash
consoleforge config
```

Prints effective, non-secret configuration: data and log directories, provider, sanitized
connection target, timeouts, retry policy, plugin counts, mode and registered worker count.
It never prints a connection string, user id or password.

### `clear` / `cls`

```bash
consoleforge clear
```

In the shell, clears scrollback. In one-shot mode, emits the ANSI clear-screen sequence only
when color/ANSI output is enabled; otherwise it is a no-op.

### `exit` / `quit` / `q`

```bash
consoleforge exit
```

In the shell, leaves immediately. In one-shot mode it is a successful no-op command that
exists for symmetry and scripted use.

---

## Database commands

All database commands use `ConnectionStrings:ConsoleForge` unless `--connection` is passed.
The scripts are copied next to the executable from `db/`.

### `db check`

```bash
consoleforge db check
```

Calls `dbo.usp_System_Ping` and prints database, server, product version and server UTC
time. Returns `3` when the connection string is missing or SQL Server cannot be reached.
If `ConsoleForge:Data:Provider=InMemory`, it reports that no SQL Server is used.

### `db init`

```bash
consoleforge db init
consoleforge db init --database ConsoleForge_Dev
consoleforge db init --no-seed
```

Creates the database when missing, then applies:

1. `db/10_schema.sql` (tables, constraints, indexes),
2. `db/20_procedures.sql` (`CREATE OR ALTER` procedures),
3. `db/30_seed.sql` (idempotent MERGE sample data).

`--database` overrides the database in the connection string. `--no-seed` skips sample data.

### `db procs`

```bash
consoleforge db procs
consoleforge db procs --database ConsoleForge_Dev
```

Re-applies only `20_procedures.sql`. Safe to run repeatedly.

### `db seed`

```bash
consoleforge db seed
```

Re-applies only `30_seed.sql`. The seed uses email as a natural key, so it updates the three
demo rows rather than duplicating them.

### `db reset`

```bash
consoleforge db reset --yes
consoleforge db reset --yes --database ConsoleForge_Dev
```

Drops and recreates the target database, then applies schema, procedures and seed data.
Requires `--yes`; refuses `master`, `model`, `msdb` and `tempdb`. This is destructive and is
intended for local development only.

---

## Diagnostics plugin

### `echo`

```bash
consoleforge echo hello world
consoleforge echo --upper --repeat 3 hello
consoleforge echo --fail status
```

Prints arguments joined by spaces. Options: `--upper`, `--repeat <1-100>`, `--fail` (returns
exit code `1` after printing, for script testing).

### `sysinfo`

```bash
consoleforge sysinfo
consoleforge --json sysinfo
```

Shows runtime, OS, architecture, processor count, process id, memory, uptime, directories and
plugin summary. `--json` prints the same data as a single JSON document.

### `plugins`

```bash
consoleforge plugins
consoleforge --json plugins
```

Lists discovered plugins with state (`loaded`, `disabled`, `failed`), version, command and
worker counts, and the folder or error detail. The host discovers folders containing
`plugin.json`; see [extending.md](extending.md).

### `worker`

```bash
consoleforge worker list
consoleforge worker start heartbeat
consoleforge worker stop heartbeat
consoleforge worker restart heartbeat
consoleforge --json worker list
```

Controls `IBackgroundWorker` instances. `list` shows state, restart count, last heartbeat and
last message. In one-shot mode, pass `--with-workers` to start workers before the command;
otherwise use `worker start` in the shell or set `ConsoleForge:Workers:AutoStart=true`.

### `sleep`

```bash
consoleforge sleep 2.5
consoleforge --with-workers sleep 10
```

Cancellable delay from 0.1 to 3600 seconds. Useful for observing worker lifecycle and Ctrl+C
behavior.

---

## Customers plugin

The Customers plugin chooses its repository at startup from
`ConsoleForge:Data:Provider`: `SqlServer` (the default) uses stored procedures;
`InMemory` uses a process-local demo repository.

### `customer list`

```bash
consoleforge customer list
consoleforge customer list --search ada --limit 10
consoleforge --json customer list --limit 5
```

Options: `--search <text>` matches name, email or company (case-insensitive contains);
`--limit <1-500>` defaults to 25. Human output is a table; JSON is
`{ count, items: [...] }`.

### `customer get`

```bash
consoleforge customer get 11111111-1111-1111-1111-111111111111
consoleforge --json customer get 11111111-1111-1111-1111-111111111111
```

Shows one customer, or exits `1` when the id is valid but not found. An invalid GUID is a
usage error (`2`). JSON uses the same `{ count, items }` shape.

### `customer add`

```bash
consoleforge customer add "Ada Lovelace" ada@example.com
consoleforge customer add "Katherine Johnson" katherine@example.com --company NASA --status active
```

Arguments: `name`, `email`. Options: `--company`, `--status` (`active`, `inactive`,
`prospect`). Email is unique and lower-cased. Returns the created row in JSON mode.

### `customer update`

```bash
consoleforge customer update 11111111-... --status inactive
consoleforge customer update 11111111-... --name "Ada L." --version 3
consoleforge customer update 11111111-... --company ""
```

Arguments: `id`. Options: `--name`, `--email`, `--company`, `--status`, `--version`.
Unspecified fields keep their current values. `--company ""` clears the company. The version
defaults to the current row version; pass the version you read to enforce optimistic
concurrency. A stale version returns a conflict from the procedure (`50003` → exit `1` for
this command's error mapping; the message names the conflict).

### `customer delete`

```bash
consoleforge customer delete 11111111-... --yes
```

Requires `--yes`. The SQL procedure throws `50002` when the row is missing; the in-memory
repository throws the same typed exception. A successful delete emits a small JSON object in
`--json` mode.

### `customer import`

```bash
consoleforge customer import samples/customers.csv --dry-run
consoleforge customer import samples/customers.csv
```

Imports CSV with columns `name,email,company,status`; the header row is optional. Quoted
fields, commas inside quotes and doubled quotes are supported by the minimal splitter. Rows
are normalized and validated before writing. SQL mode upserts by email inside one
transaction; any failure rolls the whole batch back. `--dry-run` parses and validates without
writing. JSON mode returns `{ parsed, imported, dryRun }`.

Example file: [`samples/customers.csv`](../samples/customers.csv).

---

## Error handling

- Usage errors print a message and return `2`; in the shell they are shown in the status
  area and scrollback.
- Database errors are translated by type, not by parsing messages:
  `DatabaseUnavailableException` → `3`, `DataValidationException` → `2`, other
  `DataAccessException` → `1`.
- Ctrl+C cancels the active command and returns `130` in one-shot mode.
- `--verbose` adds the exception and timing to stderr; it never changes stdout's machine
  format.
