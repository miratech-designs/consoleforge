using System.Globalization;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace ConsoleForge.App.Logging;

public sealed record LoggingOptions(
    LogLevel MinimumLevel,
    string Directory,
    string FilePrefix,
    bool Verbose)
{
    public static LoggingOptions FromConfiguration(IConfiguration configuration, string dataDirectory)
    {
        var text = configuration["Logging:LogLevel:Default"];
        var level = !string.IsNullOrWhiteSpace(text) &&
                    Enum.TryParse<LogLevel>(text, ignoreCase: true, out var parsed)
            ? parsed
            : LogLevel.Information;

        var directory = configuration["ConsoleForge:Logging:Directory"];
        directory = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(dataDirectory, "logs")
            : Cli.AppPaths.Expand(directory);

        var verbose = configuration.GetValue("ConsoleForge:Logging:Verbose", false);

        return new LoggingOptions(level, directory, "consoleforge", verbose);
    }
}

/// <summary>
/// Minimal, dependency-free file logger. One file per day, auto-flushed, shared
/// for read so <c>tail -f</c> works while the app runs.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly object _gate = new();
    private readonly StreamWriter _writer;
    private readonly LogLevel _minimumLevel;

    public FileLoggerProvider(LoggingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _minimumLevel = options.MinimumLevel;

        Directory.CreateDirectory(options.Directory);
        FilePath = Path.Combine(
            options.Directory,
            $"{options.FilePrefix}-{DateTime.UtcNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");

        _writer = new StreamWriter(new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            AutoFlush = true,
        };
    }

    public string FilePath { get; }

    public LogLevel MinimumLevel => _minimumLevel;

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        lock (_gate)
        {
            _writer.Dispose();
        }
    }

    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTimeOffset.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} [{Abbreviate(level)}] {category}: {message}");

        lock (_gate)
        {
            _writer.WriteLine(line);
            if (exception is not null)
            {
                _writer.WriteLine(exception);
            }
        }
    }

    internal static string Abbreviate(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "CRT",
        _ => "???",
    };

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _provider;
        private readonly string _category;

        public FileLogger(FileLoggerProvider provider, string category)
        {
            _provider = provider;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None && logLevel >= _provider.MinimumLevel;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            _provider.Write(logLevel, _category, formatter(state, exception), exception);
        }
    }
}

/// <summary>Writes warnings and errors to stderr in CLI mode; silent in TUI mode.</summary>
public sealed class StderrLoggerProvider : ILoggerProvider
{
    private readonly TextWriter _writer;
    private readonly LogLevel _minimumLevel;

    public StderrLoggerProvider(TextWriter writer, LogLevel minimumLevel)
    {
        _writer = writer;
        _minimumLevel = minimumLevel;
    }

    public ILogger CreateLogger(string categoryName) => new StderrLogger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class StderrLogger : ILogger
    {
        private readonly StderrLoggerProvider _provider;
        private readonly string _category;

        public StderrLogger(StderrLoggerProvider provider, string category)
        {
            _provider = provider;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel != LogLevel.None && logLevel >= _provider._minimumLevel;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            _provider._writer.WriteLine(
                $"consoleforge: {FileLoggerProvider.Abbreviate(logLevel)} {_category}: {formatter(state, exception)}");

            if (exception is not null && logLevel >= LogLevel.Debug)
            {
                _provider._writer.WriteLine(exception);
            }
        }
    }
}
