namespace ConsoleForge.Contracts.Plugins;

public enum PluginState
{
    Loaded,
    Disabled,
    Failed,
}

/// <summary>Diagnostics view of a discovered plugin, shown by <c>plugins</c>.</summary>
public sealed record PluginInfo(
    string Id,
    string Name,
    string Version,
    string Directory,
    PluginState State,
    int CommandCount,
    int WorkerCount,
    string? Error = null);

public interface IPluginCatalog
{
    IReadOnlyList<PluginInfo> Plugins { get; }
}

/// <summary>JSON shape of a plugin's <c>plugin.json</c> manifest.</summary>
public sealed class PluginManifest
{
    public string? Id { get; set; }

    public string? Name { get; set; }

    public string? Version { get; set; }

    public string? Description { get; set; }

    /// <summary>File name of the entry assembly, relative to the plugin folder.</summary>
    public string? EntryAssembly { get; set; }

    /// <summary>Minimum host version required, for example <c>0.1.0</c>.</summary>
    public string? MinimumHostVersion { get; set; }

    /// <summary>
    /// Plugin contract version the plugin was compiled against, for example
    /// <c>1.0</c>. Optional for plugins built before contract versioning; such
    /// plugins are assumed compatible with the host's current major version.
    /// </summary>
    public string? ContractVersion { get; set; }

    public bool Enabled { get; set; } = true;
}
