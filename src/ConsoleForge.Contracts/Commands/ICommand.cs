namespace ConsoleForge.Contracts.Commands;

/// <summary>
/// A unit of work that can be invoked from the command line and from the
/// interactive shell. Implementations are registered as singletons, so they
/// must be stateless (all per-run state lives in the invocation or locals).
/// </summary>
public interface ICommand
{
    CommandDescriptor Descriptor { get; }

    Task<CommandResult> ExecuteAsync(
        CommandInvocation invocation,
        ICommandContext context,
        CancellationToken cancellationToken);
}
