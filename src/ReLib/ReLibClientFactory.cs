using System.Net.Http.Headers;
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
using ReLib.Engine.Installer.Installers;
using ReLib.Meta.Resolution.Graph;
using ReLib.Meta.Resolution.Merging;
using ReLib.Meta.Resolution.SourceAggregation;
using ReLib.Services;

/// <summary>Static factory for constructing a fully wired ReLibClient from ReLibClientOptions.
/// The single composition root — all defaults live here, not in services.
/// Per-operation knobs (install concurrency/retries, launch memory/window/hooks) are NOT
/// baked here: callers pass <see cref="ReLib.Engine.Abstractions.Install.InstallOptions"/> /
/// <see cref="ReLib.Engine.Abstractions.Launch.LaunchOptions"/> per call.</summary>
public static class ReLibClientFactory
{
    /// <summary>Default HTTP timeout for a client-owned HttpClient.</summary>
    public static readonly TimeSpan DefaultHttpTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Create a fully wired ReLibClient from options.</summary>
    /// <param name="options">Structural options for the client.</param>
    /// <exception cref="ArgumentNullException">Thrown when options.Meta.Source is null.</exception>
    public static ReLibClient Create(ReLibClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.Meta.Source == null)
            throw new ArgumentNullException(nameof(options), "options.Meta.Source is required.");

        var loggerFactory = options.LoggerFactory ?? NullLoggerFactory.Instance;
        var logger = loggerFactory.CreateLogger<ReLibClient>();

        var ownsHttp = options.HttpClient == null;
        HttpClient http;
        if (ownsHttp)
        {
            http = new HttpClient { Timeout = DefaultHttpTimeout };
            // Maven/Cloudflare endpoints reject a request with no product identity; every
            // download and metadata request through this client now carries one.
            http.DefaultRequestHeaders.UserAgent.Add(
                new ProductInfoHeaderValue("ReLib", "0.1"));
        }
        else
        {
            http = options.HttpClient!;
        }

        // Engine infrastructure
        var placeholderResolver = new PlaceholderResolver();
        var javaLocator = options.Java.Locator ?? new JavaRuntimeLocator();
        var manifestResolver = new JavaRuntimeManifestResolver(http);

        var processLauncher = options.Launch.ProcessLauncher
            ?? new ProcessLauncher(loggerFactory.CreateLogger<ProcessLauncher>());
        var shellRunner = options.Launch.ShellCommandRunner
            ?? new SystemShellRunner(loggerFactory.CreateLogger<SystemShellRunner>());
        var traitHandler = new TraitApplier(loggerFactory.CreateLogger<TraitApplier>());

        var gameInstaller = new ParallelGameInstaller(
            http,
            logger: loggerFactory.CreateLogger<ParallelGameInstaller>());

        var processorRunner = options.Installer.ProcessorRunner
            ?? new SystemInstallerProcessorRunner(
                loggerFactory.CreateLogger<SystemInstallerProcessorRunner>());

        // Default runtime source chain: Mojang → Adoptium. Defaults live here, not in the installer.
        var javaSource = options.Java.RuntimeSource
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
            javaLocator, javaInstaller, manifestResolver, javaSource,
            logger: loggerFactory.CreateLogger<JavaRuntimeService>());

        // The Launch module: one place for the whole launch story.
        var tierStrategies = options.Launch.TierStrategies ?? LaunchTierStrategies.CreateDefault();
        var executor = new LaunchExecutor(
            javaService, processLauncher, shellRunner,
            placeholderResolver, traitHandler, tierStrategies,
            logger: loggerFactory.CreateLogger<LaunchExecutor>());

        var contextBuilder = new ContextBuilder();

        // Meta resolution with disk cache. Paths left ReLib — the launcher supplies
        // options.Meta.CacheDirectory; a caller that omits it falls back to a CWD cache dir.
        var cacheDir = options.Meta.CacheDirectory
            ?? Path.Combine(Environment.CurrentDirectory, "cache", "meta");
        var effectiveSource = new CachingMetaSource(
            options.Meta.Source, cacheDir,
            options.Meta.ComponentCacheLifetime, options.Meta.IndexCacheLifetime);

        var resolver = new DependencyGraphResolver(effectiveSource);
        var merger = new ProfileMerger();

        // Services
        var extractor = new GameFileExtractor();
        var installService = new InstallService(
            extractor, gameInstaller, javaService, http, processorRunner,
            loggerFactory.CreateLogger<InstallService>());
        var authService = new AuthService();

        return new ReLibClient(
            resolver, merger,
            installService, executor, javaService, authService,
            contextBuilder,
            http, options.Auth,
            logger,
            ownsHttpClient: ownsHttp);
    }
}
