namespace ConsoleForge.Contracts.Commands;

/// <summary>All commands known to the host, keyed by canonical verb path.</summary>
public interface ICommandRegistry
{
    IReadOnlyList<ICommand> Commands { get; }

    ICommand? Find(string verb);
}
