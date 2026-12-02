using System.Reflection;
using System.Text.Json;

using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Contracts.Workers;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ConsoleForge.App.Plugins;

public sealed class PluginOptions
{
    public List<string> Paths { get; set; } = [];

    public List<string> Disabled { get; set; } = [];
}

public sealed class PluginCatalog : IPluginCatalog
{
    private readonly List<PluginInfo> _plugins = [];

    public IReadOnlyList<PluginInfo> Plugins => _plugins;

    public void Add(PluginInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _plugins.Add(info);
    }

    public int LoadedCount => _plugins.Count(plugin => plugin.State == PluginState.Loaded);
}

/// <summary>Discovers plugin folders, validates manifests and loads assemblies.</summary>
public sealed class PluginLoader
{
    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILogger<PluginLoader> _logger;

    public PluginLoader(ILogger<PluginLoader> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public IReadOnlyList<PluginInfo> Load(
        IReadOnlyList<string> directories,
        IReadOnlyList<string> disabledIds,
        Version hostVersion,
        IServiceCollection services,
        IConfiguration configuration,
        PluginCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(directories);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(catalog);

        var disabled = new HashSet<string>(disabledIds, StringComparer.OrdinalIgnoreCase);
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<PluginInfo>();

        foreach (var directory in directories)
        {
            foreach (var folder in EnumeratePluginFolders(directory))
            {
                var fullPath = Path.GetFullPath(folder);
                if (!seenFolders.Add(fullPath))
                {
                    continue;
                }

                var info = LoadOne(fullPath, disabled, hostVersion, services, configuration, seenIds);
                results.Add(info);
                catalog.Add(info);
            }

            // A folder with assemblies but no manifest is the most common
            // deployment mistake (plugin.json missing from the publish output or
            // not copied). Surface it instead of silently ignoring the folder.
            foreach (var folder in EnumerateManifestlessFolders(directory))
            {
                var fullPath = Path.GetFullPath(folder);
                if (!seenFolders.Add(fullPath))
                {
                    continue;
                }

                var folderName = Path.GetFileName(fullPath);
                _logger.LogWarning(
                    "Plugin folder {Folder} contains assemblies but no plugin.json; reported as failed.",
                    fullPath);

                var info = Failed(
                    folderName,
                    folderName,
                    "0.0.0",
                    fullPath,
                    "Missing plugin.json manifest; a plugin folder must contain plugin.json.");
                results.Add(info);
                catalog.Add(info);
            }
        }

        return results;
    }

    /// <summary>
    /// Resolution order: explicit CLI folders, configured folders, the folder
    /// next to the executable, then the repository's dev staging folder.
    /// Relative candidates resolve against <paramref name="relativeTo"/> (the
    /// process working directory). Non-existent directories are ignored, so all
    /// layouts share one code path.
    /// </summary>
    public static IReadOnlyList<string> ResolveDirectories(
        PluginOptions options,
        IReadOnlyList<string> commandLineDirectories,
        string relativeTo)
    {
        var candidates = new List<string>();
        candidates.AddRange(commandLineDirectories);
        candidates.AddRange(options.Paths);
        var basePlugins = Path.Combine(AppContext.BaseDirectory, "plugins");
        candidates.Add(basePlugins);

        // Only fall back to the repository's development staging folder when
        // the application folder has no plugins of its own. A published layout
        // next to the repo would otherwise load the same plugin twice (once from
        // dist/plugins and once from artifacts/plugins) and report a conflict.
        if (!EnumeratePluginFolders(basePlugins).Any())
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
                 directory is not null;
                 directory = directory.Parent)
            {
                var staging = Path.Combine(directory.FullName, "artifacts", "plugins");
                if (Directory.Exists(staging))
                {
                    candidates.Add(staging);
                    break;
                }
            }
        }

        var resolved = new List<string>();
        foreach (var candidate in candidates)
        {
            string fullPath;
            try
            {
                fullPath = candidate.StartsWith('~')
                    ? Cli.AppPaths.Expand(candidate)
                    : Path.IsPathRooted(candidate)
                        ? Path.GetFullPath(candidate)
                        : Path.GetFullPath(Path.Combine(relativeTo, candidate));
            }
            catch (Exception)
            {
                continue;
            }

            if (Directory.Exists(fullPath) &&
                !resolved.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
            {
                resolved.Add(fullPath);
            }
        }

        return resolved;
    }

    private static IEnumerable<string> EnumeratePluginFolders(string root)
    {
        if (!Directory.Exists(root))
        {
            yield break;
        }

        if (File.Exists(Path.Combine(root, "plugin.json")))
        {
            yield return root;
            yield break;
        }

        foreach (var folder in Directory.EnumerateDirectories(root).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(folder, "plugin.json")))
            {
                yield return folder;
            }
        }
    }

    /// <summary>
    /// Direct children of a plugin root that look like a plugin (they contain
    /// assemblies) but have no manifest. When the root itself is a plugin, its
    /// own subfolders (runtimes, lib, ...) are not inspected.
    /// </summary>
    private static IEnumerable<string> EnumerateManifestlessFolders(string root)
    {
        if (!Directory.Exists(root) ||
            File.Exists(Path.Combine(root, "plugin.json")))
        {
            yield break;
        }

        foreach (var folder in Directory.EnumerateDirectories(root).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(folder, "plugin.json")))
            {
                continue;
            }

            if (Directory.EnumerateFiles(folder, "*.dll", SearchOption.TopDirectoryOnly).Any())
            {
                yield return folder;
            }
        }
    }

    private PluginInfo LoadOne(
        string folder,
        IReadOnlySet<string> disabledIds,
        Version hostVersion,
        IServiceCollection services,
        IConfiguration configuration,
        ISet<string> seenIds)
    {
        var folderName = Path.GetFileName(folder);
        var manifestPath = Path.Combine(folder, "plugin.json");

        PluginManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(manifestPath), ManifestJson)
                       ?? throw new InvalidDataException("Manifest is empty.");
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Could not read plugin manifest {Manifest}.", manifestPath);
            return Failed(folderName, folderName, "0.0.0", folder, "Invalid plugin.json: " + exception.Message);
        }

        var id = string.IsNullOrWhiteSpace(manifest.Id) ? folderName : manifest.Id.Trim();
        var name = string.IsNullOrWhiteSpace(manifest.Name) ? id : manifest.Name.Trim();

        if (!seenIds.Add(id))
        {
            return Failed(id, name, manifest.Version ?? "0.0.0", folder, $"Duplicate plugin id '{id}'.");
        }

        if (!manifest.Enabled)
        {
            return new PluginInfo(id, name, manifest.Version ?? "0.0.0", folder, PluginState.Disabled, 0, 0);
        }

        if (disabledIds.Contains(id))
        {
            return new PluginInfo(
                id,
                name,
                manifest.Version ?? "0.0.0",
                folder,
                PluginState.Disabled,
                0,
                0,
                "Disabled by configuration.");
        }

        if (TryParseVersion(manifest.MinimumHostVersion) is { } minimum && minimum > hostVersion)
        {
            return Failed(
                id,
                name,
                manifest.Version ?? "0.0.0",
                folder,
                $"Requires host {minimum} but this host is {hostVersion}.");
        }

        if (!string.IsNullOrWhiteSpace(manifest.ContractVersion))
        {
            if (TryParseVersion(manifest.ContractVersion) is not { } contractVersion)
            {
                return Failed(
                    id,
                    name,
                    manifest.Version ?? "0.0.0",
                    folder,
                    $"Invalid contractVersion '{manifest.ContractVersion}'. Use a version such as '1.0'.");
            }

            if (!IsContractCompatible(contractVersion, PluginContract.CurrentVersion))
            {
                return Failed(
                    id,
                    name,
                    manifest.Version ?? "0.0.0",
                    folder,
                    $"Requires plugin contracts {contractVersion} but this host provides {PluginContract.CurrentVersion}.");
            }
        }
        else
        {
            _logger.LogInformation(
                "Plugin {Id} does not declare 'contractVersion'; assuming it targets contracts {Version}.",
                id,
                PluginContract.CurrentVersion);
        }

        try
        {
            var entryAssembly = ResolveEntryAssembly(folder, folderName, manifest);
            var loadContext = new PluginLoadContext(entryAssembly);
            var assembly = loadContext.LoadFromAssemblyPath(entryAssembly);

            var moduleTypes = GetModuleTypes(assembly);
            if (moduleTypes.Count == 0)
            {
                return Failed(
                    id,
                    name,
                    manifest.Version ?? "0.0.0",
                    folder,
                    $"No IPluginModule implementation found in {Path.GetFileName(entryAssembly)}.");
            }

            // Stage every service registration for this plugin in a private
            // collection. The host collection is only mutated after all modules
            // have registered successfully, so a broken plugin contributes
            // nothing at all (not just no commands).
            var staging = new ServiceCollection();
            var registrations = new List<PluginRegistrationContext>();
            foreach (var type in moduleTypes)
            {
                if (Activator.CreateInstance(type) is not IPluginModule module)
                {
                    throw new InvalidOperationException($"Could not create plugin module '{type.FullName}'.");
                }

                var registration = new PluginRegistrationContext(module.Descriptor, staging, configuration);
                module.Register(registration);
                registrations.Add(registration);

                _logger.LogInformation(
                    "Plugin {Id} module {Module} declared {Commands} commands and {Workers} workers.",
                    module.Descriptor.Id,
                    type.Name,
                    registration.CommandCount,
                    registration.WorkerCount);
            }

            // Add the command/worker descriptors to the staging collection, then
            // copy the complete plugin contribution to the host in one pass.
            foreach (var registration in registrations)
            {
                registration.Commit();
            }

            foreach (var descriptor in staging)
            {
                services.Add(descriptor);
            }

            var commandCount = registrations.Sum(registration => registration.CommandCount);
            var workerCount = registrations.Sum(registration => registration.WorkerCount);

            return new PluginInfo(
                id,
                name,
                manifest.Version ?? "0.0.0",
                folder,
                PluginState.Loaded,
                commandCount,
                workerCount);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Plugin {Id} failed to load from {Folder}.", id, folder);
            return Failed(id, name, manifest.Version ?? "0.0.0", folder, exception.Message);
        }
    }

    private static List<Type> GetModuleTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes()
                .Where(type => typeof(IPluginModule).IsAssignableFrom(type) &&
                               type is { IsAbstract: false, IsInterface: false } &&
                               type.GetConstructor(Type.EmptyTypes) is not null)
                .ToList();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types
                .Where(type => type is not null &&
                               typeof(IPluginModule).IsAssignableFrom(type) &&
                               type is { IsAbstract: false, IsInterface: false })
                .Cast<Type>()
                .ToList();
        }
    }

    private static string ResolveEntryAssembly(string folder, string folderName, PluginManifest manifest)
    {
        if (!string.IsNullOrWhiteSpace(manifest.EntryAssembly))
        {
            var declared = Path.Combine(folder, manifest.EntryAssembly);
            return File.Exists(declared)
                ? Path.GetFullPath(declared)
                : throw new FileNotFoundException(
                    $"Entry assembly '{manifest.EntryAssembly}' was not found in {folder}.");
        }

        var conventional = Path.Combine(folder, folderName + ".dll");
        if (File.Exists(conventional))
        {
            return Path.GetFullPath(conventional);
        }

        var candidates = Directory.GetFiles(folder, "*.dll")
            .Where(path =>
            {
                var name = Path.GetFileNameWithoutExtension(path);
                return !name.StartsWith("ConsoleForge.", StringComparison.OrdinalIgnoreCase) &&
                       !name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) &&
                       !name.StartsWith("System.", StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();

        return candidates.Length == 1
            ? Path.GetFullPath(candidates[0])
            : throw new InvalidOperationException(
                "Set 'entryAssembly' in plugin.json when the plugin DLL name is not unique.");
    }

    private static Version? TryParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return Version.TryParse(text.TrimStart('v', 'V'), out var version) ? version : null;
    }

    /// <summary>
    /// A plugin is compatible when it targets the same contract major version and
    /// no newer minor version than the host provides.
    /// </summary>
    private static bool IsContractCompatible(Version plugin, Version host) =>
        plugin.Major == host.Major && plugin.Minor <= host.Minor;

    private static PluginInfo Failed(string id, string name, string version, string folder, string error) =>
        new(id, name, version, folder, PluginState.Failed, 0, 0, error);
}

/// <summary>
/// Collects registrations from one plugin module and applies them atomically.
/// </summary>
internal sealed class PluginRegistrationContext : IPluginRegistrationContext
{
    private readonly List<Type> _commands = [];
    private readonly List<Type> _workers = [];

    public PluginRegistrationContext(
        PluginDescriptor plugin,
        IServiceCollection services,
        IConfiguration configuration)
    {
        Plugin = plugin;
        Services = services;
        Configuration = configuration;
    }

    public PluginDescriptor Plugin { get; }

    public IServiceCollection Services { get; }

    public IConfiguration Configuration { get; }

    public int CommandCount => _commands.Count;

    public int WorkerCount => _workers.Count;

    public void AddCommand<TCommand>()
        where TCommand : class, ICommand => _commands.Add(typeof(TCommand));

    public void AddWorker<TWorker>()
        where TWorker : class, IBackgroundWorker => _workers.Add(typeof(TWorker));

    public void Commit()
    {
        foreach (var command in _commands)
        {
            Services.Add(ServiceDescriptor.Singleton(typeof(ICommand), command));
        }

        foreach (var worker in _workers)
        {
            Services.Add(ServiceDescriptor.Singleton(typeof(IBackgroundWorker), worker));
        }
    }
}
