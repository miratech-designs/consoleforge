using System.Reflection;
using System.Runtime.Loader;

namespace ConsoleForge.App.Plugins;

/// <summary>
/// Isolated load context: plugin private dependencies load from the plugin
/// folder, while contract/infrastructure assemblies bind to the host copy so
/// types are shared. This is the standard .NET plugin pattern.
/// </summary>
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    /// <summary>
    /// Assemblies whose types cross the plugin boundary. They must have exactly
    /// one identity in the process, so they always bind to the host copy.
    /// </summary>
    private static readonly HashSet<string> SharedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "ConsoleForge.App",
        "ConsoleForge.Contracts",
        "ConsoleForge.Data",
        "ConsoleForge.Tui",
        "netstandard",
        "mscorlib",
    };

    private readonly AssemblyDependencyResolver? _resolver;
    private readonly string _directory;

    public PluginLoadContext(string entryAssemblyPath)
        : base($"plugin:{Path.GetFileNameWithoutExtension(entryAssemblyPath)}", isCollectible: false)
    {
        _directory = Path.GetDirectoryName(entryAssemblyPath)!;

        try
        {
            _resolver = new AssemblyDependencyResolver(entryAssemblyPath);
        }
        catch (Exception)
        {
            // No deps.json (for example a single-file plugin): fall back to
            // probing the plugin directory.
            _resolver = null;
        }
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        var name = assemblyName.Name;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        if (SharedAssemblies.Contains(name))
        {
            // Returning null lets the default context resolve the host copy.
            return null;
        }

        // Framework and Microsoft-published assemblies keep host identity when
        // the host already ships them: contract types such as ILogger,
        // IConfiguration and SqlConnection must not be duplicated. Ask the
        // default context first; when it cannot supply the assembly, the plugin
        // may legitimately carry its own copy (Microsoft.Data.Sqlite,
        // System.Drawing.Common, ...), so fall through to the plugin folder
        // instead of failing the load.
        if (IsPlatformAssembly(name) && TryLoadFromHost(assemblyName) is { } hostAssembly)
        {
            return hostAssembly;
        }

        var path = _resolver?.ResolveAssemblyToPath(assemblyName);
        if (path is null)
        {
            var candidate = Path.Combine(_directory, name + ".dll");
            if (File.Exists(candidate))
            {
                path = candidate;
            }
        }

        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }

    private static bool IsPlatformAssembly(string name) =>
        name.Equals("System", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("System.", StringComparison.OrdinalIgnoreCase) ||
        name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase);

    private static Assembly? TryLoadFromHost(AssemblyName assemblyName)
    {
        try
        {
            return Default.LoadFromAssemblyName(assemblyName);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (FileLoadException)
        {
            return null;
        }
    }
}
