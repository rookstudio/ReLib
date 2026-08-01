using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ReLib;

using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Java;
using ReLib.Engine.Java.Sources;
using ReLib.Engine.Launch;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Launch.Tiers;
using ReLib.Engine.Placeholders;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Process;
using ReLib.Engine.Process.Shell;
using ReLib.Engine.Abstractions.Traits;
using ReLib.Engine.Traits;
using ReLib.Engine.Installer;
using ReLib.Meta.Resolution.Graph;
using ReLib.Meta.Resolution.Merging;
using ReLib.Meta.Resolution.SourceAggregation;
using ReLib.Services;

/// <summary>Static factory for constructing a fully wired ReLibClient from ReLibConfig.
/// The single composition root — all defaults live here, not in services.</summary>
public static class ReLibClientFactory
{
    /// <summary>Create a fully wired ReLibClient from configuration.</summary>
    /// <param name="config">All configuration knobs for ReLib.</param>
    /// <exception cref="ArgumentNullException">Thrown when config.Meta.Source is null.</exception>
    public static ReLibClient Create(ReLibConfig config)
    {
        if (config.Meta.Source == null)
            throw new ArgumentNullException(nameof(config), "config.Meta.Source is required.");

        var loggerFactory = config.LoggerFactory ?? NullLoggerFactory.Instance;
        var logger = loggerFactory.CreateLogger<ReLibClient>();

        var ownsHttp = config.Network.HttpClient == null;
        var http = ownsHttp
            ? new HttpClient { Timeout = config.Network.HttpTimeout }
            : config.Network.HttpClient!;

        // Engine infrastructure
        var placeholderResolver = new PlaceholderResolver();
        var javaLocator = config.Java.Locator ?? new JavaRuntimeLocator();
        var manifestResolver = new JavaRuntimeManifestResolver(http);

        var processLauncher = config.Launch.ProcessLauncher
            ?? new ProcessLauncher(loggerFactory.CreateLogger<ProcessLauncher>());
        var shellRunner = config.Launch.ShellCommandRunner
            ?? new SystemShellRunner(loggerFactory.CreateLogger<SystemShellRunner>());
        var traitHandler = new TraitApplier(loggerFactory.CreateLogger<TraitApplier>());

        var gameInstaller = new ParallelGameInstaller(
            http,
            maxRetries: config.Install.DownloadRetryCount,
            logger: loggerFactory.CreateLogger<ParallelGameInstaller>());

        // Default runtime source chain: Mojang → Adoptium. Defaults live here, not in the installer.
        var javaSource = config.Java.RuntimeSource
            ?? new CompositeJavaRuntimeSource(
                new List<IJavaRuntimeSource>
                {
                    new MojangJavaRuntimeSource(http, gameInstaller),
                    new AdoptiumJavaRuntimeSource(http),
                },
                loggerFactory.CreateLogger<CompositeJavaRuntimeSource>());

        var javaInstaller = new JavaRuntimeInstaller(
            javaLocator, javaSource,
            logger: loggerFactory.CreateLogger<JavaRuntimeInstaller>());

        var javaService = new JavaRuntimeService(
            javaLocator, javaInstaller, manifestResolver,
            logger: loggerFactory.CreateLogger<JavaRuntimeService>());

        // The Launch module: one place for the whole launch story.
        var tierStrategies = config.Launch.TierStrategies ?? LaunchTierStrategies.CreateDefault();
        var executor = new LaunchExecutor(
            javaService, processLauncher, shellRunner,
            placeholderResolver, traitHandler, tierStrategies,
            config.Paths,
            preLaunchCommand: config.Launch.PreLaunchCommand,
            postExitCommand: config.Launch.PostExitCommand,
            logger: loggerFactory.CreateLogger<LaunchExecutor>());

        var contextBuilder = new ContextBuilder();

        // Meta resolution with disk cache
        var cacheDir = config.Meta.CacheDirectory
            ?? config.Paths.MetadataCacheDirectory
            ?? Path.Combine(
                config.Paths.LibrariesDirectory ?? Environment.CurrentDirectory,
                "cache", "meta");
        var effectiveSource = new CachingMetaSource(config.Meta.Source, cacheDir);

        var resolver = new DependencyGraphResolver(effectiveSource);
        var merger = new ProfileMerger();

        // Services
        var extractor = new GameFileExtractor();
        var installService = new InstallService(
            extractor, gameInstaller, javaService, http,
            loggerFactory.CreateLogger<InstallService>());
        var authService = new AuthService();

        return new ReLibClient(
            resolver, merger,
            installService, executor, authService,
            contextBuilder,
            http, config.Paths, config.Launch, config.Auth,
            logger,
            ownsHttpClient: ownsHttp);
    }
}
