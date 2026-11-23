using ConsoleForge.Contracts.Commands;

namespace ConsoleForge.App.Cli;

/// <summary>
/// Resolves plugin commands to their implementations and detects collisions at
/// startup rather than at first use.
/// </summary>
public sealed class CommandRegistry : ICommandRegistry
{
    private readonly Dictionary<string, ICommand> _byVerb = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<ICommand> _commands = [];

    public IReadOnlyList<ICommand> Commands => _commands;

    public ICommand? Find(string verb)
    {
        if (string.IsNullOrWhiteSpace(verb))
        {
            return null;
        }

        return _byVerb.TryGetValue(verb.Trim(), out var command) ? command : null;
    }

    public void Initialize(IEnumerable<ICommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);

        var list = commands.ToArray();
        var byVerb = new Dictionary<string, ICommand>(StringComparer.OrdinalIgnoreCase);
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var command in list)
        {
            if (string.IsNullOrWhiteSpace(command.Descriptor.Name))
            {
                throw new InvalidOperationException($"Command '{command.GetType().FullName}' has no name.");
            }

            foreach (var verb in command.Descriptor.Verbs)
            {
                if (byVerb.TryGetValue(verb, out var existing))
                {
                    throw new InvalidOperationException(
                        $"Command conflict: '{verb}' is declared by both " +
                        $"'{existing.GetType().Name}' and '{command.GetType().Name}'.");
                }

                byVerb[verb] = command;
                owners[verb] = command.Descriptor.Name;
            }
        }

        _commands = list
            .OrderBy(command => command.Descriptor.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _byVerb.Clear();

        foreach (var pair in byVerb)
        {
            _byVerb[pair.Key] = pair.Value;
        }
    }
}
