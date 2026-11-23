namespace ConsoleForge.App.Cli;

/// <summary>Per-user locations for history and logs. XDG-friendly on Unix, profile-based on Windows.</summary>
public static class AppPaths
{
    public static string ResolveDataDirectory(string? configured)
    {
        var directory = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".consoleforge")
            : Expand(configured);

        Directory.CreateDirectory(directory);
        return directory;
    }

    public static string Expand(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var expanded = path.StartsWith('~')
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                path.TrimStart('~').TrimStart('/', '\\'))
            : path;

        expanded = Environment.ExpandEnvironmentVariables(expanded);
        return Path.GetFullPath(expanded);
    }
}
