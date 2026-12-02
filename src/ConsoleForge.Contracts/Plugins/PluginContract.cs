namespace ConsoleForge.Contracts.Plugins;

/// <summary>
/// Version of the plugin contract surface (commands, workers, registration and
/// the types they expose). Additive changes bump the minor version; breaking
/// changes bump the major version.
///
/// A plugin may declare the version it was compiled against in
/// <c>plugin.json</c> as <c>"contractVersion": "1.0"</c>. The host rejects a
/// plugin that requires a newer contract or a different major version, instead
/// of loading it and failing later when a command is invoked.
/// </summary>
public static class PluginContract
{
    /// <summary>The contract version implemented by this host.</summary>
    public static Version CurrentVersion { get; } = new(1, 0);
}
