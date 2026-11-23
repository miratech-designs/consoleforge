using System.Diagnostics;

using ConsoleForge.Contracts.Cli;
using ConsoleForge.Contracts.Commands;
using ConsoleForge.Data;

namespace ConsoleForge.App.Cli;

public sealed record CommandExecution(CommandResult Result, TimeSpan Elapsed, Exception? Exception);

/// <summary>
/// Runs one parsed command and translates infrastructure exceptions into exit
/// codes. Nothing is written here: the caller decides how to render results,
/// which keeps interactive and CLI behavior independently testable.
/// </summary>
public sealed class CommandDispatcher
{
    public static async Task<CommandExecution> ExecuteAsync(
        ParsedCommandLine commandLine,
        ICommandContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commandLine);

        var invocation = new CommandInvocation
        {
            Command = commandLine.Command,
            Verb = commandLine.Verb,
            Arguments = commandLine.Arguments,
            Options = commandLine.Options,
        };

        var stopwatch = Stopwatch.StartNew();

        try
        {
            var result = await commandLine.Command
                .ExecuteAsync(invocation, context, cancellationToken)
                .ConfigureAwait(false);

            stopwatch.Stop();
            return new CommandExecution(result, stopwatch.Elapsed, Exception: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            stopwatch.Stop();
            return new CommandExecution(CommandResult.Cancelled(), stopwatch.Elapsed, Exception: null);
        }
        catch (DatabaseUnavailableException exception)
        {
            stopwatch.Stop();
            return new CommandExecution(CommandResult.Unavailable(exception.Message), stopwatch.Elapsed, exception);
        }
        catch (DataValidationException exception)
        {
            stopwatch.Stop();
            return new CommandExecution(CommandResult.Usage(exception.Message), stopwatch.Elapsed, exception);
        }
        catch (DataAccessException exception)
        {
            stopwatch.Stop();
            return new CommandExecution(CommandResult.Fail(exception.Message), stopwatch.Elapsed, exception);
        }
        catch (Exception exception)
        {
            stopwatch.Stop();
            return new CommandExecution(CommandResult.Fail(exception.Message), stopwatch.Elapsed, exception);
        }
    }
}
