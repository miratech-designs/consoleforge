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
    private static readonly HashSet<string> SharedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "ConsoleForge.App",
        "ConsoleForge.Contracts",
        "ConsoleForge.Data",
        "ConsoleForge.Tui",
        "netstandard",
        "mscorlib",
    };

    private static readonly string[] SharedPrefixes =
    [
        "System.",
        "Microsoft.",
    ];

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

        if (SharedAssemblies.Contains(name) ||
            SharedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            // Returning null lets the default context resolve the host copy.
            return null;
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
}
