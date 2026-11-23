using ConsoleForge.App.Cli;
using ConsoleForge.App.Output;
using ConsoleForge.App.Workers;
using ConsoleForge.Contracts.Cli;
using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Output;
using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Contracts.Workers;
using ConsoleForge.Data;
using ConsoleForge.Tui;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ConsoleForge.App.Tui;

/// <summary>
/// The interactive shell: header, scrollback, input line, status bar and help
/// overlay. Commands are the same objects the CLI uses; only the output sink and
/// key handling differ.
/// </summary>
public sealed class InteractiveShell : IDisposable
{
    private readonly Terminal _terminal;
    private readonly InputReader _input = new();
    private readonly TuiOutput _output;
    private readonly ICommandRegistry _registry;
    private readonly CommandLineParser _parser;
    private readonly ICommandContext _context;
    private readonly WorkerHost _workers;
    private readonly ISqlConnectionFactory _connectionFactory;
    private readonly TuiTheme _theme;
    private readonly ScrollbackBuffer _scroll;
    private readonly InputLine _line = new();
    private readonly List<string> _history = [];
    private readonly string _historyPath;
    private readonly int _historyLimit;
    private readonly bool _verbose;
    private readonly CancellationToken _lifetime;

    private int _historyIndex;
    private List<StyledLine>? _overlay;
    private int _overlayScroll;
    private bool _running;
    private Task<CommandExecution>? _execution;
    private CancellationTokenSource? _executionCts;
    private string _activeCommand = string.Empty;
    private string? _statusMessage;
    private OutputStyle _statusStyle = OutputStyle.Muted;
    private DateTimeOffset _statusUntil;
    private int _spinnerFrame;
    private bool _quit;
    private int _lastWidth = 80;
    private int _cursorX;
    private int _cursorY;

    private List<string> _completionCandidates = [];
    private string _completionPrefix = string.Empty;
    private int _completionIndex;
    private bool _completionActive;

    public InteractiveShell(
        Terminal terminal,
        TuiOutput output,
        ICommandRegistry registry,
        CommandLineParser parser,
        ICommandContext context,
        WorkerHost workers,
        ISqlConnectionFactory connectionFactory,
        TuiTheme theme,
        AppInfo app,
        IConfiguration configuration,
        bool verbose,
        CancellationToken lifetime)
    {
        _terminal = terminal;
        _output = output;
        _registry = registry;
        _parser = parser;
        _context = context;
        _workers = workers;
        _connectionFactory = connectionFactory;
        _theme = theme;
        _verbose = verbose;
        _lifetime = lifetime;

        var maxScrollback = Math.Max(500, configuration.GetValue("ConsoleForge:Tui:MaxScrollbackLines", 5000));
        _scroll = new ScrollbackBuffer(maxScrollback);
        _historyLimit = Math.Max(20, configuration.GetValue("ConsoleForge:Tui:HistorySize", 200));
        _historyPath = Path.Combine(app.DataDirectory, "history.txt");
        LoadHistory();
        _historyIndex = _history.Count;
    }

    public void Dispose()
    {
        _executionCts?.Dispose();
        _input.Dispose();
    }

    public async Task<int> RunAsync()
    {
        _terminal.Enter();
        _input.Start();

        if (_context.Configuration.GetValue("ConsoleForge:Workers:AutoStart", false))
        {
            await _workers.StartAsync(_lifetime).ConfigureAwait(false);
        }

        PrintWelcome();

        var (width, height) = _terminal.GetSize();
        var buffer = new ScreenBuffer(width, height);

        try
        {
            while (!_quit && !_lifetime.IsCancellationRequested)
            {
                var size = _terminal.GetSize();
                if (size.Width != buffer.Width || size.Height != buffer.Height)
                {
                    buffer.Resize(size.Width, size.Height);
                }

                _lastWidth = buffer.Width;

                DrainOutput();
                CompleteExecutionIfDone();

                Draw(buffer);
                _terminal.Render(buffer);

                var (cursorX, cursorY, visible) = GetCursor();
                _terminal.SetCursor(cursorX, cursorY, visible);

                if (_statusMessage is not null && DateTimeOffset.UtcNow > _statusUntil)
                {
                    _statusMessage = null;
                }

                var key = await WaitForKeyAsync(_running ? 80 : 150).ConfigureAwait(false);
                if (key is not null)
                {
                    HandleKey(key.Value);
                }
            }
        }
        finally
        {
            _executionCts?.Cancel();
            SaveHistory();
            _input.Dispose();
            _terminal.Exit();
        }

        return 0;
    }

    private void PrintWelcome()
    {
        var plugins = _context.Plugins.Plugins;
        var loaded = plugins.Count(plugin => plugin.State == PluginState.Loaded);

        _scroll.Add($"ConsoleForge {_context.App.Version} · interactive mode", _theme.Heading);
        _scroll.Add(
            $"Type a command, 'help' for the list, or press F1. {_registry.Commands.Count} commands from {loaded} plugin(s).",
            _theme.Muted);
        _scroll.Add($"Database: {_connectionFactory.Describe()}", _theme.Muted);
        _scroll.Add(string.Empty, _theme.Text);
    }

    private async Task<ConsoleKeyInfo?> WaitForKeyAsync(int milliseconds)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
        timeout.CancelAfter(milliseconds);
        return await _input.ReadAsync(timeout.Token).ConfigureAwait(false);
    }

    private void DrainOutput()
    {
        while (_output.TryDequeue(out var item))
        {
            switch (item)
            {
                case PendingText text:
                    _scroll.Add(text.Text, _theme.For(text.Style));
                    break;
                case PendingTable table:
                    _scroll.AddRange(TableRenderer.Render(table.Table, _theme, Math.Max(20, _lastWidth - 4)));
                    break;
                case PendingClear:
                    _scroll.Clear();
                    break;
            }
        }
    }

    private void CompleteExecutionIfDone()
    {
        if (_execution is null || !_execution.IsCompleted)
        {
            return;
        }

        CommandExecution execution;
        try
        {
            execution = _execution.Result;
        }
        catch (Exception exception)
        {
            execution = new CommandExecution(CommandResult.Fail(exception.Message), TimeSpan.Zero, exception);
        }

        _execution = null;
        _running = false;
        _executionCts?.Dispose();
        _executionCts = null;
        _output.FlushPartial();

        var result = execution.Result;
        if (!string.IsNullOrWhiteSpace(result.Message))
        {
            _output.WriteLine(
                result.Message!,
                result.IsSuccess ? OutputStyle.Muted : OutputStyle.Error);
        }

        if (execution.Exception is not null && _verbose)
        {
            _output.WriteLine(execution.Exception.ToString(), OutputStyle.Muted);
        }

        if (result.ExitCode == ExitCodes.Cancelled)
        {
            _statusMessage = "Cancelled";
            _statusStyle = OutputStyle.Warning;
        }
        else if (result.IsSuccess)
        {
            _statusMessage = $"{_theme.Glyphs.Check} {_activeCommand} ({execution.Elapsed.TotalMilliseconds:0} ms)";
            _statusStyle = OutputStyle.Success;
        }
        else
        {
            _statusMessage = $"{_theme.Glyphs.CrossMark} {_activeCommand} exited with {result.ExitCode}";
            _statusStyle = OutputStyle.Error;
        }

        _statusUntil = DateTimeOffset.UtcNow.AddSeconds(6);
    }

    private void Draw(ScreenBuffer buffer)
    {
        buffer.Clear(_theme.Background);
        DrawHeader(buffer);

        var bodyHeight = Math.Max(1, buffer.Height - 3);
        var body = new Rect(1, 1, Math.Max(1, buffer.Width - 2), bodyHeight);

        if (_overlay is not null)
        {
            DrawOverlay(buffer, body);
        }
        else
        {
            DrawScrollback(buffer, body);
        }

        DrawInput(buffer, buffer.Height - 2);
        DrawStatus(buffer, buffer.Height - 1);
    }

    private void DrawHeader(ScreenBuffer buffer)
    {
        buffer.Fill(new Rect(0, 0, buffer.Width, 1), ' ', _theme.Header);

        var title = $" {_theme.Glyphs.Bullet} ConsoleForge {_context.App.Version}";
        buffer.Write(0, 0, title, _theme.HeaderTitle);

        var plugins = _context.Plugins.Plugins;
        var loaded = plugins.Count(plugin => plugin.State == PluginState.Loaded);
        var failed = plugins.Count(plugin => plugin.State == PluginState.Failed);
        var workers = _workers.Snapshot();
        var running = workers.Count(worker => worker.State is WorkerState.Running or WorkerState.Starting);

        var right =
            $"{_registry.Commands.Count} commands  ·  {loaded} plugins" +
            (failed > 0 ? $" ({failed} failed)" : string.Empty) +
            $"  ·  workers {running}/{workers.Count} ";

        if (right.Length < buffer.Width - title.Length - 2)
        {
            buffer.Write(buffer.Width - right.Length, 0, right, _theme.Header);
        }
    }

    private void DrawScrollback(ScreenBuffer buffer, Rect body)
    {
        var lines = _scroll.Render(body.Width, body.Height);
        for (var index = 0; index < lines.Count && index < body.Height; index++)
        {
            buffer.Write(body.X, body.Y + index, lines[index].Text, lines[index].Style, body.Width);
        }
    }

    private void DrawInput(ScreenBuffer buffer, int y)
    {
        if (y < 0)
        {
            return;
        }

        buffer.Fill(new Rect(0, y, buffer.Width, 1), ' ', _theme.Background);
        buffer.Write(1, y, _theme.Glyphs.Prompt, _theme.InputPrompt);

        var view = _line.GetView(Math.Max(1, buffer.Width - 5));
        buffer.Write(3, y, view.Text, _theme.Input);

        _cursorX = Math.Min(buffer.Width - 1, 3 + view.CursorOffset);
        _cursorY = y;

        if (_running)
        {
            var spinner = _theme.Glyphs.Spinner[_spinnerFrame % _theme.Glyphs.Spinner.Count];
            var hint = $" {spinner} {_activeCommand}";
            if (hint.Length < buffer.Width)
            {
                buffer.Write(buffer.Width - hint.Length, y, hint, _theme.Accent);
            }
        }
    }

    private void DrawStatus(ScreenBuffer buffer, int y)
    {
        var left = new List<StatusSegment>();

        if (!_scroll.IsAtBottom)
        {
            left.Add(new StatusSegment($"↑ {_scroll.ScrollFromBottom} wrapped lines", _theme.Warning));
        }

        if (_running)
        {
            _spinnerFrame++;
            var spinner = _theme.Glyphs.Spinner[_spinnerFrame % _theme.Glyphs.Spinner.Count];
            left.Add(new StatusSegment($"{spinner} {_activeCommand}", _theme.Accent));
        }
        else if (_statusMessage is not null)
        {
            left.Add(new StatusSegment(_statusMessage, _theme.For(_statusStyle)));
        }
        else
        {
            left.Add(new StatusSegment("Ready", _theme.Muted));
        }

        if (_completionActive && _completionCandidates.Count > 0)
        {
            var preview = string.Join("  ", _completionCandidates.Take(5));
            left.Add(new StatusSegment(
                $"Tab {_completionIndex + 1}/{_completionCandidates.Count}: {preview}",
                _theme.Muted));
        }

        var right = _running
            ? new List<StatusSegment>
            {
                new("Ctrl+C cancel", _theme.StatusKey),
                new("Ctrl+Q quit", _theme.StatusKey),
            }
            : new List<StatusSegment>
            {
                new("F1 help", _theme.StatusKey),
                new("Tab complete", _theme.StatusKey),
                new("Ctrl+Q quit", _theme.StatusKey),
            };

        StatusBarRenderer.Draw(buffer, y, left, right, _theme.StatusBar, _theme.StatusBar);
    }

    private void DrawOverlay(ScreenBuffer buffer, Rect body)
    {
        var lines = _overlay ?? [];
        var width = Math.Min(Math.Max(40, body.Width - 4), 100);
        var height = Math.Min(Math.Max(6, lines.Count + 2), Math.Max(6, body.Height));
        var x = Math.Max(0, (buffer.Width - width) / 2);
        var y = Math.Max(0, body.Y + ((body.Height - height) / 2));

        var rect = new Rect(x, y, Math.Min(width, buffer.Width), Math.Min(height, buffer.Height));
        buffer.DrawBox(rect, _theme.Glyphs, _theme.Border, _theme.Panel, " Help · Esc to close ", _theme.Heading);

        var visible = Math.Max(0, rect.Height - 2);
        var maxScroll = Math.Max(0, lines.Count - visible);
        _overlayScroll = Math.Clamp(_overlayScroll, 0, maxScroll);

        for (var index = 0; index < visible && _overlayScroll + index < lines.Count; index++)
        {
            var line = lines[_overlayScroll + index];
            buffer.Write(rect.X + 2, rect.Y + 1 + index, line.Text, line.Style, rect.Width - 4);
        }
    }

    private (int X, int Y, bool Visible) GetCursor()
    {
        if (_overlay is not null || _running || _quit)
        {
            return (0, 0, false);
        }

        return (_cursorX, _cursorY, true);
    }

    private void HandleKey(ConsoleKeyInfo key)
    {
        var control = key.Modifiers.HasFlag(ConsoleModifiers.Control);
        var alt = key.Modifiers.HasFlag(ConsoleModifiers.Alt);

        switch (key.Key)
        {
            case ConsoleKey.F1:
                ToggleHelp();
                return;
            case ConsoleKey.F10:
                _quit = true;
                return;
            case ConsoleKey.Escape:
                if (_overlay is not null)
                {
                    _overlay = null;
                }
                else
                {
                    _line.Clear();
                    ResetCompletion();
                }

                return;
            case ConsoleKey.Enter:
                Submit();
                return;
            case ConsoleKey.Tab:
                Complete();
                return;
            case ConsoleKey.UpArrow:
                if (_overlay is not null)
                {
                    _overlayScroll = Math.Max(0, _overlayScroll - 1);
                }
                else
                {
                    NavigateHistory(-1);
                }

                return;
            case ConsoleKey.DownArrow:
                if (_overlay is not null)
                {
                    _overlayScroll++;
                }
                else
                {
                    NavigateHistory(1);
                }

                return;
            case ConsoleKey.PageUp:
                if (_overlay is not null)
                {
                    _overlayScroll = Math.Max(0, _overlayScroll - 10);
                }
                else
                {
                    _scroll.ScrollBy(-Math.Max(1, _terminal.GetSize().Height - 4));
                }

                return;
            case ConsoleKey.PageDown:
                if (_overlay is not null)
                {
                    _overlayScroll += 10;
                }
                else
                {
                    _scroll.ScrollBy(Math.Max(1, _terminal.GetSize().Height - 4));
                }

                return;
            case ConsoleKey.Home:
                _line.MoveHome();
                ResetCompletion();
                return;
            case ConsoleKey.End:
                _line.MoveEnd();
                ResetCompletion();
                return;
            case ConsoleKey.Backspace:
                _line.Backspace();
                ResetCompletion();
                return;
            case ConsoleKey.Delete:
                _line.DeleteForward();
                ResetCompletion();
                return;
            case ConsoleKey.LeftArrow:
                _line.MoveLeft(alt);
                ResetCompletion();
                return;
            case ConsoleKey.RightArrow:
                _line.MoveRight(alt);
                ResetCompletion();
                return;
        }

        if (control)
        {
            switch (key.Key)
            {
                case ConsoleKey.Q:
                    _quit = true;
                    return;
                case ConsoleKey.C:
                    Cancel();
                    return;
                case ConsoleKey.L:
                    _scroll.Clear();
                    return;
                case ConsoleKey.A:
                    _line.MoveHome();
                    return;
                case ConsoleKey.E:
                    _line.MoveEnd();
                    return;
                case ConsoleKey.U:
                    _line.DeleteToStart();
                    return;
                case ConsoleKey.K:
                    _line.DeleteToEnd();
                    return;
                case ConsoleKey.W:
                    _line.DeleteWordBefore();
                    return;
            }
        }

        if (!char.IsControl(key.KeyChar) && !control && !alt)
        {
            _line.Insert(key.KeyChar.ToString());
            ResetCompletion();
        }
    }

    private void Submit()
    {
        var text = _line.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        _line.Clear();
        ResetCompletion();
        AddHistory(text);

        if (_running)
        {
            _statusMessage = "A command is already running — Ctrl+C cancels.";
            _statusStyle = OutputStyle.Warning;
            _statusUntil = DateTimeOffset.UtcNow.AddSeconds(4);
            return;
        }

        _output.WriteLine($"{_theme.Glyphs.Prompt} {text}", OutputStyle.Muted);

        var tokens = CommandLineTokenizer.Split(text);
        var parsed = _parser.Parse(tokens);

        if (!parsed.Success)
        {
            _output.WriteLine(parsed.Error!, OutputStyle.Error);
            _output.WriteLine("Type 'help' for commands.", OutputStyle.Muted);
            ReturnToReady("Parse error");
            return;
        }

        if (parsed.CommandLine is null)
        {
            _statusMessage = "Type a command, or 'help'.";
            _statusStyle = OutputStyle.Muted;
            _statusUntil = DateTimeOffset.UtcNow.AddSeconds(4);
            return;
        }

        if (parsed.CommandLine.Verb is "exit" or "quit" or "q")
        {
            _quit = true;
            return;
        }

        if (parsed.HelpRequested)
        {
            HelpFormatter.WriteCommand(_output, parsed.CommandLine.Command, _context.App);
            ReturnToReady("Help");
            return;
        }

        _activeCommand = parsed.CommandLine.Verb;
        _executionCts = new CancellationTokenSource();
        _running = true;
        _statusMessage = null;
        _execution = CommandDispatcher.ExecuteAsync(parsed.CommandLine, _context, _executionCts.Token);
    }

    private void ReturnToReady(string message)
    {
        _statusMessage = message;
        _statusStyle = OutputStyle.Muted;
        _statusUntil = DateTimeOffset.UtcNow.AddSeconds(3);
    }

    private void Cancel()
    {
        if (_running)
        {
            _executionCts?.Cancel();
            _statusMessage = "Cancelling…";
            _statusStyle = OutputStyle.Warning;
            _statusUntil = DateTimeOffset.UtcNow.AddSeconds(5);
            return;
        }

        _line.Clear();
        ResetCompletion();
        _statusMessage = "Ctrl+Q quits.";
        _statusStyle = OutputStyle.Muted;
        _statusUntil = DateTimeOffset.UtcNow.AddSeconds(3);
    }

    private void ToggleHelp()
    {
        _overlay = _overlay is null ? ShellHelp.Build(_registry, _context, _theme) : null;
        _overlayScroll = 0;
    }

    private void NavigateHistory(int direction)
    {
        if (_history.Count == 0)
        {
            return;
        }

        if (_historyIndex < 0 || _historyIndex > _history.Count)
        {
            _historyIndex = _history.Count;
        }

        _historyIndex = Math.Clamp(_historyIndex + direction, 0, _history.Count);

        if (_historyIndex == _history.Count)
        {
            _line.Clear();
            return;
        }

        _line.SetText(_history[_historyIndex]);
        ResetCompletion();
    }

    private void AddHistory(string text)
    {
        if (_history.Count > 0 && string.Equals(_history[^1], text, StringComparison.Ordinal))
        {
            return;
        }

        _history.Add(text);
        if (_history.Count > _historyLimit)
        {
            _history.RemoveRange(0, _history.Count - _historyLimit);
        }

        _historyIndex = _history.Count;
    }

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(_historyPath))
            {
                return;
            }

            foreach (var line in File.ReadLines(_historyPath).TakeLast(_historyLimit))
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    _history.Add(line);
                }
            }
        }
        catch (Exception)
        {
            // History is a convenience; never block startup.
        }
    }

    private void SaveHistory()
    {
        try
        {
            File.WriteAllLines(_historyPath, _history.TakeLast(_historyLimit));
        }
        catch (Exception)
        {
            // Best effort only.
        }
    }

    private void Complete()
    {
        var (prefix, candidates, start) = BuildCompletions();
        if (candidates.Count == 0)
        {
            return;
        }

        var sameSet = _completionActive &&
                      string.Equals(_completionPrefix, prefix, StringComparison.Ordinal) &&
                      _completionCandidates.SequenceEqual(candidates, StringComparer.Ordinal);

        if (sameSet)
        {
            _completionIndex = (_completionIndex + 1) % candidates.Count;
        }
        else
        {
            _completionIndex = 0;
            _completionPrefix = prefix;
            _completionCandidates = candidates;
            _completionActive = true;
        }

        var chosen = candidates[_completionIndex];
        var suffix = chosen.StartsWith("--", StringComparison.Ordinal) ? string.Empty : " ";
        _line.SetText(_line.Text[..start] + chosen + suffix);

        _statusMessage = $"{_completionIndex + 1}/{candidates.Count}: {string.Join("  ", candidates.Take(6))}";
        _statusStyle = OutputStyle.Muted;
        _statusUntil = DateTimeOffset.UtcNow.AddSeconds(4);

        if (!chosen.StartsWith("--", StringComparison.Ordinal))
        {
            // Command completion is a one-shot action.
            _completionActive = false;
            _completionCandidates = [];
        }
    }

    private (string Prefix, List<string> Candidates, int Start) BuildCompletions()
    {
        var text = _line.Text;
        var tokens = CommandLineTokenizer.Split(text);
        var trailingSpace = text.Length > 0 && char.IsWhiteSpace(text[^1]);

        if (!trailingSpace && tokens.Count > 0 && tokens[^1].StartsWith('-'))
        {
            var prefix = tokens[^1];
            var command = FindByTokens(tokens.Take(tokens.Count - 1).ToList());
            var options = command?.Descriptor.Options ?? [];
            var candidates = options
                .Concat(BootstrapOptions.GlobalOptions)
                .Select(option => "--" + option.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(candidate => candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(candidate => candidate, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return (prefix, candidates, text.Length - prefix.Length);
        }

        if (tokens.Count <= 1)
        {
            var prefix = tokens.Count > 0 ? tokens[0] : string.Empty;
            var candidates = _registry.Commands
                .Where(command => !command.Descriptor.Hidden)
                .Select(command => command.Descriptor.Name)
                .Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return (prefix, candidates, 0);
        }

        return (string.Empty, [], 0);
    }

    private ICommand? FindByTokens(IReadOnlyList<string> tokens)
    {
        if (tokens.Count == 0)
        {
            return null;
        }

        var verb = string.Join(' ', tokens);
        var exact = _registry.Find(verb);
        if (exact is not null)
        {
            return exact;
        }

        return _registry.Commands
            .Where(command => command.Descriptor.Name.StartsWith(verb, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(command => command.Descriptor.Name.Length)
            .FirstOrDefault();
    }

    private void ResetCompletion()
    {
        _completionActive = false;
        _completionCandidates = [];
        _completionPrefix = string.Empty;
        _completionIndex = 0;
    }
}
