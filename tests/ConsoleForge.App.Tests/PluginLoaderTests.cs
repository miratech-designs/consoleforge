using ConsoleForge.App.Plugins;
using ConsoleForge.Contracts.Plugins;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ConsoleForge.App.Tests;

[TestClass]
public sealed class PluginLoaderTests
{
    private string _root = string.Empty;

    [TestInitialize]
    public void Initialize()
    {
        _root = Path.Combine(
            Path.GetTempPath(),
            "consoleforge-plugin-tests",
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A failed delete must not mask the test result.
        }
        catch (UnauthorizedAccessException)
        {
            // A failed delete must not mask the test result.
        }
    }

    [TestMethod]
    public void ResolveDirectories_ResolvesRelativePathsAgainstTheGivenDirectory()
    {
        var relative = Path.Combine("relative", "plugins");
        Directory.CreateDirectory(Path.Combine(_root, relative));

        var resolved = PluginLoader.ResolveDirectories(
            new PluginOptions { Paths = [relative] },
            [],
            _root);

        CollectionAssert.Contains(
            resolved.ToList(),
            Path.Combine(_root, relative));
    }

    [TestMethod]
    public void Load_RejectsNewerContractVersionBeforeTouchingTheAssembly()
    {
        var folder = Path.Combine(_root, "future");
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, "plugin.json"),
            """
            {
              "id": "future",
              "name": "Future",
              "version": "1.0.0",
              "contractVersion": "99.0"
            }
            """);

        var catalog = LoadPlugins();

        Assert.HasCount(1, catalog.Plugins);
        Assert.AreEqual(PluginState.Failed, catalog.Plugins[0].State);
        StringAssert.Contains(catalog.Plugins[0].Error, "contracts 99.0");
    }

    [TestMethod]
    public void Load_RejectsDifferentContractMajorVersion()
    {
        var folder = Path.Combine(_root, "breaking");
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, "plugin.json"),
            """
            {
              "id": "breaking",
              "name": "Breaking",
              "version": "1.0.0",
              "contractVersion": "2.0"
            }
            """);

        var catalog = LoadPlugins();

        Assert.HasCount(1, catalog.Plugins);
        Assert.AreEqual(PluginState.Failed, catalog.Plugins[0].State);
        StringAssert.Contains(catalog.Plugins[0].Error, "contracts 2.0");
    }

    [TestMethod]
    public void Load_RejectsMalformedContractVersion()
    {
        var folder = Path.Combine(_root, "malformed");
        Directory.CreateDirectory(folder);
        File.WriteAllText(
            Path.Combine(folder, "plugin.json"),
            """
            {
              "id": "malformed",
              "name": "Malformed",
              "version": "1.0.0",
              "contractVersion": "not-a-version"
            }
            """);

        var catalog = LoadPlugins();

        Assert.HasCount(1, catalog.Plugins);
        Assert.AreEqual(PluginState.Failed, catalog.Plugins[0].State);
        StringAssert.Contains(catalog.Plugins[0].Error, "Invalid contractVersion");
    }

    [TestMethod]
    public void Load_ReportsFolderWithAssembliesButNoManifest()
    {
        var folder = Path.Combine(_root, "forgot-manifest");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "forgot-manifest.dll"), "not an assembly");

        var catalog = LoadPlugins();

        Assert.HasCount(1, catalog.Plugins);
        Assert.AreEqual(PluginState.Failed, catalog.Plugins[0].State);
        StringAssert.Contains(catalog.Plugins[0].Error, "plugin.json");
    }

    [TestMethod]
    public void Load_DoesNotReportPluginSubfoldersAsManifestless()
    {
        var folder = Path.Combine(_root, "valid-plugin");
        Directory.CreateDirectory(Path.Combine(folder, "runtimes"));
        File.WriteAllText(Path.Combine(folder, "plugin.json"), """{ "id": "valid", "name": "Valid" }""");
        File.WriteAllText(Path.Combine(folder, "runtimes", "native.dll"), "not an assembly");

        var catalog = LoadPlugins(folder);

        // The folder itself is a plugin (and fails for a different reason); its
        // runtimes subfolder must not be reported as a missing manifest.
        Assert.HasCount(1, catalog.Plugins);
        Assert.AreEqual(PluginState.Failed, catalog.Plugins[0].State);
        StringAssert.Contains(catalog.Plugins[0].Error, "entryAssembly");
    }

    private PluginCatalog LoadPlugins(params string[] directories)
    {
        var catalog = new PluginCatalog();
        var loader = new PluginLoader(NullLogger<PluginLoader>.Instance);

        loader.Load(
            directories.Length == 0 ? [_root] : directories,
            [],
            new Version(0, 1, 0),
            new ServiceCollection(),
            new ConfigurationBuilder().Build(),
            catalog);

        return catalog;
    }
}
