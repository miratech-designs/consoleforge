using ConsoleForge.Contracts.Commands;

namespace ConsoleForge.App.Cli;

/// <summary>
/// Options that must be understood before the service provider exists (plugin
/// directories, configuration path, connection override). Everything else is
/// parsed later, once plugins have contributed their commands.
/// </summary>
public sealed class BootstrapOptions
{
    public bool ShowHelp { get; private set; }

    public bool ShowVersion { get; private set; }

    public bool NoColor { get; private set; }

    public bool Json { get; private set; }

    public bool Verbose { get; private set; }

    public bool WithWorkers { get; private set; }

    public bool StrictPlugins { get; private set; }

    public bool AsciiGlyphs { get; private set; }

    public string? ConfigPath { get; private set; }

    public string? ConnectionString { get; private set; }

    public List<string> PluginDirectories { get; } = [];

    /// <summary>The original process arguments, kept so the command parser sees them unchanged.</summary>
    public IReadOnlyList<string> RawArguments { get; private set; } = [];

    public static BootstrapOptions Parse(IReadOnlyList<string> args)
    {
        var options = new BootstrapOptions { RawArguments = args.ToArray() };

        for (var index = 0; index < args.Count; index++)
        {
            var token = args[index];
            if (token == "--")
            {
                break;
            }

            var (name, inlineValue) = Split(token);
            switch (name)
            {
                case "--help":
                case "-h":
                    options.ShowHelp = true;
                    break;
                case "--version":
                    options.ShowVersion = true;
                    break;
                case "--no-color":
                    options.NoColor = true;
                    break;
                case "--ascii":
                    options.AsciiGlyphs = true;
                    break;
                case "--json":
                    options.Json = true;
                    break;
                case "--verbose":
                case "-v":
                    options.Verbose = true;
                    break;
                case "--with-workers":
                    options.WithWorkers = true;
                    break;
                case "--strict-plugins":
                    options.StrictPlugins = true;
                    break;
                case "--config":
                    options.ConfigPath = inlineValue ?? TakeValue(args, ref index, "--config");
                    break;
                case "--connection":
                    options.ConnectionString = inlineValue ?? TakeValue(args, ref index, "--connection");
                    break;
                case "--plugin-dir":
                    options.PluginDirectories.Add(inlineValue ?? TakeValue(args, ref index, "--plugin-dir"));
                    break;
                default:
                    // Unknown options are left for the command parser, which can
                    // produce a precise "unknown option" message in context.
                    break;
            }
        }

        return options;
    }

    /// <summary>
    /// Removes options the bootstrap phase consumed and the command parser does
    /// not know (<c>--version</c>, <c>--ascii</c>). Everything else is handed
    /// through, so global options keep working after the verb too.
    /// </summary>
    public IReadOnlyList<string> ToCommandArguments()
    {
        var result = new List<string>(RawArguments.Count);
        foreach (var token in RawArguments)
        {
            var name = token.Contains('=') ? token[..token.IndexOf('=')] : token;
            if (name is "--version" or "--ascii")
            {
                continue;
            }

            result.Add(token);
        }

        return result;
    }

    public static IReadOnlyList<CommandOption> GlobalOptions { get; } =
    [
        new CommandOption("help", "h", "Show help for the selected command."),
        new CommandOption("json", null, "Emit JSON where the command supports it."),
        new CommandOption("no-color", null, "Disable ANSI color and Unicode glyphs."),
        new CommandOption("verbose", "v", "Show verbose diagnostics and stack traces."),
        new CommandOption("plugin-dir", null, "Additional plugin folder (repeatable).", RequiresValue: true, Repeatable: true),
        new CommandOption("config", null, "Additional JSON configuration file.", RequiresValue: true),
        new CommandOption("connection", null, "SQL Server connection string override.", RequiresValue: true),
        new CommandOption("with-workers", null, "Run background workers during a one-shot command."),
        new CommandOption("strict-plugins", null, "Fail startup if any plugin cannot be loaded."),
    ];

    private static (string Name, string? Value) Split(string token)
    {
        var separator = token.IndexOf('=');
        return separator > 0
            ? (token[..separator], token[(separator + 1)..])
            : (token, null);
    }

    private static string TakeValue(IReadOnlyList<string> args, ref int index, string optionName)
    {
        if (index + 1 >= args.Count)
        {
            throw new CommandLineException($"Option '{optionName}' requires a value.");
        }

        return args[++index];
    }
}

public sealed class CommandLineException(string message) : Exception(message);
