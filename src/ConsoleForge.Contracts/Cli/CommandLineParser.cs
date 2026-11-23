using ConsoleForge.Contracts.Commands;

namespace ConsoleForge.Contracts.Cli;

/// <summary>
/// Declarative parser shared by CLI and interactive modes.
///
/// Grammar:
///   consoleforge [global options] verb-path [command options] [arguments]
///
/// Verb paths may contain spaces. Parsing is two-phase: leading global options
/// are recognized to find the verb, then every remaining token is parsed
/// against the verb's option set plus the global options.
/// </summary>
public sealed class CommandLineParser
{
    private readonly Dictionary<string, ICommand> _verbs = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<CommandOption> _globalOptions;

    public CommandLineParser(IEnumerable<ICommand> commands, IEnumerable<CommandOption>? globalOptions = null)
    {
        ArgumentNullException.ThrowIfNull(commands);

        _globalOptions = (globalOptions ?? []).ToArray();

        foreach (var command in commands)
        {
            foreach (var verb in command.Descriptor.Verbs)
            {
                if (string.IsNullOrWhiteSpace(verb))
                {
                    throw new InvalidOperationException($"Command '{command.Descriptor.Name}' declares an empty verb.");
                }

                if (!_verbs.TryAdd(verb, command))
                {
                    throw new InvalidOperationException($"Duplicate command verb '{verb}'.");
                }
            }
        }
    }

    public IReadOnlyCollection<ICommand> Commands => _verbs.Values;

    public ParseResult Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count == 0)
        {
            return ParseResult.NoCommand();
        }

        // Phase 1: consume global options that precede the verb.
        var leadingTokens = new List<string>();
        var index = 0;
        while (index < args.Count && LooksLikeOption(args[index]))
        {
            var token = args[index++];
            leadingTokens.Add(token);

            if (!token.Contains('=') &&
                TryFindGlobalOption(token, out var option) &&
                option.RequiresValue &&
                index < args.Count)
            {
                leadingTokens.Add(args[index++]);
            }
        }

        // Phase 2: resolve the longest matching verb path.
        var (command, verbWords) = ResolveVerb(args, index);
        if (command is null)
        {
            return index >= args.Count
                ? ParseResult.NoCommand()
                : ParseResult.Failure($"Unknown command '{string.Join(' ', args.Skip(index).Take(2))}'.");
        }

        // Phase 3: options and positional arguments.
        var optionIndex = BuildOptionIndex(command.Descriptor.Options.Concat(_globalOptions));
        var options = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var positionals = new List<string>();
        var helpRequested = false;
        var endOfOptions = false;

        var tokens = new List<string>(leadingTokens);
        tokens.AddRange(args.Skip(index + verbWords));

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];

            if (!endOfOptions && token == "--")
            {
                endOfOptions = true;
                continue;
            }

            if (!endOfOptions && LooksLikeOption(token))
            {
                if (!TrySplitOption(token, out var name, out var inlineValue))
                {
                    return ParseResult.Failure($"Invalid option '{token}'.");
                }

                if (string.Equals(name, "help", StringComparison.OrdinalIgnoreCase))
                {
                    helpRequested = true;
                    continue;
                }

                if (!optionIndex.TryGetValue(name, out var definition))
                {
                    return ParseResult.Failure(
                        $"Unknown option '{token}' for '{command.Descriptor.Name}'. Use 'help {command.Descriptor.Name}'.");
                }

                string value;
                if (inlineValue is not null)
                {
                    value = inlineValue;
                }
                else if (definition.RequiresValue)
                {
                    if (i + 1 >= tokens.Count)
                    {
                        return ParseResult.Failure($"Option '--{definition.Name}' requires a value.");
                    }

                    value = tokens[++i];
                }
                else
                {
                    value = "true";
                }

                if (!options.TryGetValue(definition.Name, out var values))
                {
                    values = [];
                    options[definition.Name] = values;
                }
                else if (!definition.Repeatable)
                {
                    values.Clear();
                }

                values.Add(value);
                continue;
            }

            positionals.Add(token);
        }

        var optionDictionary = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in options)
        {
            optionDictionary[pair.Key] = pair.Value.ToArray();
        }

        var parsed = new ParsedCommandLine
        {
            Command = command,
            Verb = string.Join(' ', args.Skip(index).Take(verbWords)),
            Arguments = positionals,
            Options = optionDictionary,
        };

        return ParseResult.Ok(parsed, helpRequested);
    }

    private (ICommand? Command, int Words) ResolveVerb(IReadOnlyList<string> args, int start)
    {
        if (start >= args.Count)
        {
            return (null, 0);
        }

        var maxWords = _verbs.Keys.Max(name => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        var available = Math.Min(maxWords, args.Count - start);

        for (var words = available; words >= 1; words--)
        {
            var candidate = string.Join(' ', args.Skip(start).Take(words));
            if (_verbs.TryGetValue(candidate, out var command))
            {
                return (command, words);
            }
        }

        return (null, 0);
    }

    private static Dictionary<string, CommandOption> BuildOptionIndex(IEnumerable<CommandOption> options)
    {
        var index = new Dictionary<string, CommandOption>(StringComparer.OrdinalIgnoreCase);
        foreach (var option in options)
        {
            index[option.Name] = option;
            if (!string.IsNullOrWhiteSpace(option.ShortName))
            {
                index[option.ShortName] = option;
            }
        }

        return index;
    }

    private bool TryFindGlobalOption(string token, out CommandOption option)
    {
        option = null!;
        if (!TrySplitOption(token, out var name, out _))
        {
            return false;
        }

        foreach (var candidate in _globalOptions)
        {
            if (string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(candidate.ShortName, name, StringComparison.OrdinalIgnoreCase))
            {
                option = candidate;
                return true;
            }
        }

        return false;
    }

    private static bool LooksLikeOption(string token) =>
        token.Length > 1 && token[0] == '-' && token != "-";

    private static bool TrySplitOption(string token, out string name, out string? inlineValue)
    {
        name = string.Empty;
        inlineValue = null;

        if (token.StartsWith("--", StringComparison.Ordinal))
        {
            var body = token[2..];
            var separator = body.IndexOf('=');
            if (separator >= 0)
            {
                name = body[..separator];
                inlineValue = body[(separator + 1)..];
            }
            else
            {
                name = body;
            }

            return name.Length > 0;
        }

        if (token.Length == 2 && token[0] == '-')
        {
            name = token[1..];
            return true;
        }

        return false;
    }
}
