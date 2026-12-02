using System.Reflection;
using System.Runtime.InteropServices;

using ConsoleForge.App.Cli;
using ConsoleForge.App.Commands;
using ConsoleForge.App.Logging;
using ConsoleForge.App.Output;
using ConsoleForge.App.Plugins;
using ConsoleForge.App.Tui;
using ConsoleForge.App.Workers;
using ConsoleForge.Contracts;
using ConsoleForge.Contracts.Cli;
using ConsoleForge.Contracts.Commands;
using ConsoleForge.Contracts.Output;
using ConsoleForge.Contracts.Plugins;
using ConsoleForge.Contracts.Workers;
using ConsoleForge.Data;
using ConsoleForge.Tui;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ConsoleForge.App;

/// <summary>
/// The composition root. Startup has four deliberate phases so failures happen
/// early and with a clear message:
///
///   1. bootstrap options (before configuration, because they locate it),
///   2. configuration + logging + data options,
///   3. plugin discovery and registration (before the container is built),
///   4. one-shot command execution or the interactive shell.
///
/// Nothing in phase 3 can touch the built service provider, which keeps plugin
/// startup deterministic and testable.
/// </summary>
public static class ConsoleForgeApplication
{
    private static readonly string[] ValueOptions = ["--config", "--connection", "--plugin-dir"];

    public static async Task<int> RunAsync(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        BootstrapOptions bootstrap;
        try
        {
            bootstrap = BootstrapOptions.Parse(args);
        }
        catch (CommandLineException exception)
        {
            stderr.WriteLine("consoleforge: " + exception.Message);
            return ExitCodes.Usage;
        }

        if (bootstrap.ShowVersion)
        {
            WriteVersion(stdout, bootstrap.Json);
            return ExitCodes.Success;
        }

        var interactive = ShouldStartInteractive(args, bootstrap, stdout);
        var startedAt = DateTimeOffset.UtcNow;

        var configuration = BuildConfiguration(bootstrap);
        var dataDirectory = AppPaths.ResolveDataDirectory(configuration["ConsoleForge:DataDirectory"]);
        var logging = LoggingOptions.FromConfiguration(configuration, dataDirectory)
            with
            { Verbose = bootstrap.Verbose };

        var logDirectory = logging.Directory;
        Directory.CreateDirectory(logDirectory);

        // The logger factory is created before DI because the plugin loader needs
        // a logger while the container is still being assembled.
        var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.SetMinimumLevel(bootstrap.Verbose ? LogLevel.Debug : logging.MinimumLevel);
            builder.AddProvider(new FileLoggerProvider(logging));

            if (!interactive)
            {
                builder.AddProvider(new StderrLoggerProvider(
                    stderr,
                    bootstrap.Verbose ? LogLevel.Debug : LogLevel.Warning));
            }
        });

        var options = BuildDataOptions(configuration, bootstrap);
        var pluginOptions = configuration.GetSection("ConsoleForge:Plugins").Get<PluginOptions>() ?? new PluginOptions();
        var pluginDirectories = PluginLoader.ResolveDirectories(
            pluginOptions,
            bootstrap.PluginDirectories,
            Directory.GetCurrentDirectory());

        var services = new ServiceCollection();
        var appInfo = new AppInfo(
            Name: "consoleforge",
            Version: GetVersion(),
            DataDirectory: dataDirectory,
            LogDirectory: logDirectory,
            Interactive: interactive,
            StartedAt: startedAt,
            CommandLine: args);

        var catalog = new PluginCatalog();
        var colorMode = Terminal.DetectColorMode(
            configuration["ConsoleForge:Tui:ColorMode"],
            bootstrap.NoColor,
            interactive || !Console.IsOutputRedirected);

        var theme = bootstrap.NoColor
            ? TuiTheme.Mono
            : TuiTheme.Dark with { Glyphs = bootstrap.AsciiGlyphs ? TuiGlyphs.Ascii : TuiGlyphs.Unicode };

        RegisterCoreServices(services, configuration, appInfo, catalog, loggerFactory, options);
        RegisterBuiltInCommands(services);

        if (interactive)
        {
            services.AddSingleton(new Terminal(stdout, colorMode, interactive: true));
            services.AddSingleton(theme);
            services.AddSingleton<TuiOutput>();
            services.AddSingleton<IOutput>(provider => provider.GetRequiredService<TuiOutput>());
            services.AddSingleton(provider => new InteractiveShell(
                provider.GetRequiredService<Terminal>(),
                provider.GetRequiredService<TuiOutput>(),
                provider.GetRequiredService<ICommandRegistry>(),
                provider.GetRequiredService<CommandLineParser>(),
                provider.GetRequiredService<ICommandContext>(),
                provider.GetRequiredService<WorkerHost>(),
                provider.GetRequiredService<ISqlConnectionFactory>(),
                provider.GetRequiredService<TuiTheme>(),
                provider.GetRequiredService<AppInfo>(),
                provider.GetRequiredService<IConfiguration>(),
                bootstrap.Verbose,
                CancellationToken.None));
        }
        else
        {
            services.AddSingleton<IOutput>(_ => new ConsoleOutput(stdout, stderr, bootstrap.Json, colorMode != ColorMode.None));
        }

        // Plugins register commands, workers and their own services here, before
        // the provider exists. A failing plugin contributes nothing.
        var loader = new PluginLoader(loggerFactory.CreateLogger<PluginLoader>());
        loader.Load(pluginDirectories, pluginOptions.Disabled, ParseHostVersion(), services, configuration, catalog);

        var failed = catalog.Plugins.Where(plugin => plugin.State == PluginState.Failed).ToArray();
        if (failed.Length > 0 && bootstrap.StrictPlugins)
        {
            foreach (var plugin in failed)
            {
                stderr.WriteLine($"consoleforge: plugin '{plugin.Id}' failed: {plugin.Error}");
            }

            loggerFactory.Dispose();
            return ExitCodes.Unavailable;
        }

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = false,
            ValidateScopes = false,
        });

        try
        {
            var registry = provider.GetRequiredService<CommandRegistry>();
            registry.Initialize(provider.GetServices<ICommand>());

            var parser = provider.GetRequiredService<CommandLineParser>();

            if (interactive)
            {
                var shell = provider.GetRequiredService<InteractiveShell>();
                return await shell.RunAsync().ConfigureAwait(false);
            }

            return await RunOneShotAsync(provider, parser, bootstrap, stdout, stderr, appInfo).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            stderr.WriteLine("consoleforge: " + exception.Message);
            if (bootstrap.Verbose)
            {
                stderr.WriteLine(exception);
            }

            return ExitCodes.Failure;
        }
        finally
        {
            loggerFactory.Dispose();
        }
    }

    private static async Task<int> RunOneShotAsync(
        IServiceProvider provider,
        CommandLineParser parser,
        BootstrapOptions bootstrap,
        TextWriter stdout,
        TextWriter stderr,
        AppInfo appInfo)
    {
        var output = provider.GetRequiredService<IOutput>();
        var registry = provider.GetRequiredService<ICommandRegistry>();

        var parsed = parser.Parse(bootstrap.ToCommandArguments());
        if (!parsed.Success)
        {
            stderr.WriteLine("consoleforge: " + parsed.Error);
            stderr.WriteLine($"Run '{appInfo.Name} help' for usage.");
            return ExitCodes.Usage;
        }

        if (parsed.CommandLine is null)
        {
            HelpFormatter.WriteGeneral(output, registry, appInfo);
            return ExitCodes.Success;
        }

        if (parsed.HelpRequested)
        {
            HelpFormatter.WriteCommand(output, parsed.CommandLine.Command, appInfo);
            return ExitCodes.Success;
        }

        var workers = provider.GetRequiredService<WorkerHost>();
        using var cancellation = CreateCancellation();
        var context = provider.GetRequiredService<ICommandContext>();

        if (bootstrap.WithWorkers)
        {
            await workers.StartAsync(cancellation.Token).ConfigureAwait(false);
        }

        try
        {
            var execution = await CommandDispatcher
                .ExecuteAsync(parsed.CommandLine, context, cancellation.Token)
                .ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(execution.Result.Message))
            {
                if (execution.Result.IsSuccess)
                {
                    output.WriteLine(execution.Result.Message!, OutputStyle.Muted);
                }
                else
                {
                    output.WriteError(execution.Result.Message!);
                }
            }

            if (execution.Exception is not null && bootstrap.Verbose)
            {
                stderr.WriteLine(execution.Exception);
            }

            if (bootstrap.Verbose)
            {
                stderr.WriteLine($"consoleforge: {parsed.CommandLine.Verb} finished in {execution.Elapsed.TotalMilliseconds:0} ms (exit {execution.Result.ExitCode}).");
            }

            return execution.Result.ExitCode;
        }
        finally
        {
            await workers.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void RegisterCoreServices(
        IServiceCollection services,
        IConfiguration configuration,
        AppInfo appInfo,
        PluginCatalog catalog,
        ILoggerFactory loggerFactory,
        SqlServerOptions dataOptions)
    {
        services.AddSingleton(configuration);
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton(loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));

        services.AddSingleton(appInfo);
        services.AddSingleton(catalog);
        services.AddSingleton<IPluginCatalog>(catalog);

        services.AddSqlServerDataAccess(dataOptions);
        services.AddSingleton<SqlServerDatabaseAdmin>();
        services.AddSingleton<DbScripts>();

        services.AddSingleton<CommandRegistry>();
        services.AddSingleton<ICommandRegistry>(provider => provider.GetRequiredService<CommandRegistry>());
        services.AddSingleton(provider => new CommandLineParser(
            provider.GetRequiredService<CommandRegistry>().Commands,
            BootstrapOptions.GlobalOptions));

        services.AddSingleton<WorkerHost>();
        services.AddSingleton<IWorkerMonitor>(provider => provider.GetRequiredService<WorkerHost>());

        services.AddSingleton<ICommandContext, CommandContext>();
    }

    private static void RegisterBuiltInCommands(IServiceCollection services)
    {
        services.AddSingleton<ICommand, HelpCommand>();
        services.AddSingleton<ICommand, CommandsCommand>();
        services.AddSingleton<ICommand, VersionCommand>();
        services.AddSingleton<ICommand, ConfigCommand>();
        services.AddSingleton<ICommand, ClearCommand>();
        services.AddSingleton<ICommand, ExitCommand>();

        services.AddSingleton<ICommand, DbCheckCommand>();
        services.AddSingleton<ICommand, DbInitCommand>();
        services.AddSingleton<ICommand, DbProcsCommand>();
        services.AddSingleton<ICommand, DbSeedCommand>();
        services.AddSingleton<ICommand, DbResetCommand>();
    }

    private static IConfiguration BuildConfiguration(BootstrapOptions bootstrap)
    {
        var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
                          ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                          ?? "Production";

        var builder = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: true, reloadOnChange: false);

        if (string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))
        {
            builder.AddUserSecrets(Assembly.GetExecutingAssembly(), optional: true, reloadOnChange: false);
        }

        builder.AddEnvironmentVariables("CONSOLEFORGE_");

        if (!string.IsNullOrWhiteSpace(bootstrap.ConfigPath))
        {
            var path = AppPaths.Expand(bootstrap.ConfigPath);
            builder.AddJsonFile(path, optional: false, reloadOnChange: false);
        }

        var overrides = new Dictionary<string, string?>();
        if (!string.IsNullOrWhiteSpace(bootstrap.ConnectionString))
        {
            overrides["ConnectionStrings:ConsoleForge"] = bootstrap.ConnectionString;
        }

        if (overrides.Count > 0)
        {
            builder.AddInMemoryCollection(overrides);
        }

        return builder.Build();
    }

    private static SqlServerOptions BuildDataOptions(IConfiguration configuration, BootstrapOptions bootstrap)
    {
        var options = configuration.GetSection(SqlServerOptions.SectionName).Get<SqlServerOptions>()
                      ?? new SqlServerOptions();

        var connectionString = bootstrap.ConnectionString;
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = configuration.GetConnectionString("ConsoleForge");
        }

        return options with { ConnectionString = connectionString };
    }

    private static CancellationTokenSource CreateCancellation()
    {
        var cts = new CancellationTokenSource();

        ConsoleCancelEventHandler handler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The command finished between the key press and this callback.
            }
        };

        Console.CancelKeyPress += handler;

        cts.Token.Register(() =>
        {
            try
            {
                Console.CancelKeyPress -= handler;
            }
            catch (Exception)
            {
                // Process shutdown: nothing to detach from.
            }
        });

        return cts;
    }

    /// <summary>
    /// Interactive mode is only entered for an empty command line on a real
    /// terminal. Piped input or redirected output always runs one-shot so scripts
    /// and CI never hang waiting for a key.
    /// </summary>
    private static bool ShouldStartInteractive(
        IReadOnlyList<string> args,
        BootstrapOptions bootstrap,
        TextWriter stdout)
    {
        if (bootstrap.ShowHelp || bootstrap.Json || Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            return false;
        }

        if (!ReferenceEquals(stdout, Console.Out))
        {
            return false;
        }

        if (string.Equals(Environment.GetEnvironmentVariable("TERM"), "dumb", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !HasCommandTokens(args);
    }

    private static bool HasCommandTokens(IReadOnlyList<string> args)
    {
        for (var index = 0; index < args.Count; index++)
        {
            var token = args[index];
            if (token == "--")
            {
                return index + 1 < args.Count;
            }

            if (!token.StartsWith('-') || token == "-")
            {
                return true;
            }

            if (!token.Contains('=') &&
                ValueOptions.Contains(token, StringComparer.OrdinalIgnoreCase) &&
                index + 1 < args.Count)
            {
                index++;
            }
        }

        return false;
    }

    private static void WriteVersion(TextWriter stdout, bool json)
    {
        var version = GetVersion();

        if (json)
        {
            stdout.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
            {
                app = "consoleforge",
                version,
                runtime = RuntimeInformation.FrameworkDescription,
                os = RuntimeInformation.OSDescription,
            }));

            return;
        }

        stdout.WriteLine($"consoleforge {version}");
        stdout.WriteLine(RuntimeInformation.FrameworkDescription);
        stdout.WriteLine(RuntimeInformation.OSDescription);
    }

    private static string GetVersion()
    {
        var assembly = typeof(ConsoleForgeApplication).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plus = informational.IndexOf('+');
            return plus > 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    }

    private static Version ParseHostVersion()
    {
        var text = GetVersion();
        return Version.TryParse(text, out var version) ? version : new Version(0, 1, 0);
    }
}
