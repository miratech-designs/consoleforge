namespace ConsoleForge.Contracts.Commands;

/// <summary>Process/command exit codes used consistently by CLI mode.</summary>
public static class ExitCodes
{
    public const int Success = 0;
    public const int Failure = 1;
    public const int Usage = 2;
    public const int Unavailable = 3;
    public const int Cancelled = 130;
}

/// <summary>Outcome of a command execution.</summary>
public readonly record struct CommandResult(int ExitCode, string? Message = null)
{
    public bool IsSuccess => ExitCode == ExitCodes.Success;

    public static CommandResult Ok(string? message = null) => new(ExitCodes.Success, message);

    public static CommandResult Fail(string message) => new(ExitCodes.Failure, message);

    public static CommandResult Usage(string message) => new(ExitCodes.Usage, message);

    public static CommandResult Unavailable(string message) => new(ExitCodes.Unavailable, message);

    public static CommandResult Cancelled(string message = "Cancelled.") => new(ExitCodes.Cancelled, message);
}
