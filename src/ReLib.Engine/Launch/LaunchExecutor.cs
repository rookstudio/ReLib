using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Abstractions.Traits;
using ReLib.Engine.Installer.Installers;
using ReLib.Engine.Launch.Tiers;
using ReLib.Engine.Placeholders;
using ReLib.Engine.Traits;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Launch;

/// <summary>The Launch module: owns the whole launch story — the Java step (ensure + locate as
/// one path), placeholder expansion, trait application, tier dispatch, and process start, plus
/// pre/post shell hooks. Both public members run the same pipeline, so the printed command
/// line never diverges from a real launch.
///
/// Constructed once per client with the stable pipeline infrastructure; <see cref="PathsConfig"/>
/// and per-call <see cref="LaunchOptions"/> are supplied by the caller per launch — nothing is
/// baked into the executor.</summary>
internal sealed class LaunchExecutor : ILaunchExecutor
{
    private static readonly Regex LateBoundPlaceholders = new(
        @"\$\{(?<name>classpath|module_path)\}",
        RegexOptions.Compiled);

    private readonly IJavaRuntimeService _javaService;
    private readonly IProcessLauncher _processLauncher;
    private readonly IShellCommandRunner _shellRunner;
    private readonly PlaceholderResolver _placeholderResolver;
    private readonly ITraitHandler _traitHandler;
    private readonly ILaunchTierStrategies _tierStrategies;
    private readonly ILogger? _logger;

    /// <param name="javaService">Java runtime resolution service.</param>
    /// <param name="processLauncher">Process launcher.</param>
    /// <param name="shellRunner">Shell runner for pre/post hooks.</param>
    /// <param name="placeholderResolver">Placeholder resolver.</param>
    /// <param name="traitHandler">Trait applier.</param>
    /// <param name="tierStrategies">Tier → strategy table.</param>
    /// <param name="logger">Optional logger.</param>
    public LaunchExecutor(
        IJavaRuntimeService javaService,
        IProcessLauncher processLauncher,
        IShellCommandRunner shellRunner,
        PlaceholderResolver placeholderResolver,
        ITraitHandler traitHandler,
        ILaunchTierStrategies tierStrategies,
        ILogger<LaunchExecutor>? logger = null)
    {
        _javaService = javaService ?? throw new ArgumentNullException(nameof(javaService));
        _processLauncher = processLauncher ?? throw new ArgumentNullException(nameof(processLauncher));
        _shellRunner = shellRunner ?? throw new ArgumentNullException(nameof(shellRunner));
        _placeholderResolver = placeholderResolver ?? throw new ArgumentNullException(nameof(placeholderResolver));
        _traitHandler = traitHandler ?? throw new ArgumentNullException(nameof(traitHandler));
        _tierStrategies = tierStrategies ?? throw new ArgumentNullException(nameof(tierStrategies));
        _logger = logger;
    }

    /// <summary>Run the full launch pipeline: hooks, Java step, assembly, process start.
    /// <paramref name="paths"/> and per-call <paramref name="options"/> are supplied by the
    /// caller — the executor holds no baked paths or hooks.</summary>
    public async Task<ProcessResult> LaunchAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        bool waitForExit = true,
        CancellationToken ct = default)
    {
        _logger?.LogInformation("Launching profile tier={Tier} mainClass={MainClass}",
            profile.Tier, profile.MainClass);

        // Refuse before any side effect: a pre-launch hook must not run for a profile whose
        // loader was never installed.
        EnsureLaunchable(profile, options, context, paths);

        // Pre-launch hook
        var preLaunchCommand = options?.PreLaunchCommand;
        if (preLaunchCommand != null)
        {
            var preResult = await _shellRunner.RunAsync(
                preLaunchCommand, context.GamePaths.GameDirectory, ct).ConfigureAwait(false);
            if (preResult.ExitCode != 0)
                throw new InvalidOperationException(
                    $"Pre-launch command failed with exit code {preResult.ExitCode}");
        }

        var config = await DescribeLaunchAsync(profile, context, paths, options, ct)
            .ConfigureAwait(false);
        var result = await _processLauncher.RunAsync(config, waitForExit, ct).ConfigureAwait(false);

        // Post-exit hook (skipped for detached launches — the game is still running)
        var postExitCommand = options?.PostExitCommand;
        if (postExitCommand != null && waitForExit)
        {
            await _shellRunner.RunAsync(
                postExitCommand, context.GamePaths.GameDirectory, ct).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Describe the exact invocation without starting it. This is the one assembly path:
    /// <see cref="LaunchAsync(LaunchProfile, PlaceholderContext, PathsConfig, LaunchOptions?,
    /// bool, CancellationToken)"/> and the command-line printer both call it, and the caller can
    /// hand the returned config back to <see cref="LaunchAsync(ProcessLaunchConfig, bool,
    /// CancellationToken)"/> so approval and start cannot diverge.</summary>
    public async Task<ProcessLaunchConfig> DescribeLaunchAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        CancellationToken ct = default)
    {
        // Refuse before Java resolution so the caller gets the actionable reason, not a JVM crash
        // ten seconds later.
        EnsureLaunchable(profile, options, context, paths);

        var javaPath = await ResolveJavaPathAsync(profile, context, paths, ct).ConfigureAwait(false);
        return AssembleConfig(profile, context, javaPath, options);
    }

    /// <summary>Start an already described config verbatim. No hooks run here because a
    /// <see cref="ProcessLaunchConfig"/> carries none; the profile-owning caller keeps that
    /// sequencing.</summary>
    public Task<ProcessResult> LaunchAsync(
        ProcessLaunchConfig config,
        bool waitForExit = true,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return _processLauncher.RunAsync(config, waitForExit, ct);
    }

    /// <summary>Build the command line for verification without executing (--print mode).
    /// Runs the same pipeline as <c>LaunchAsync(profile, …)</c> — including Java resolution,
    /// which may install a runtime — and throws the same exceptions. This historical overload
    /// resolves Java against empty paths; use the paths-aware overload when the caller already
    /// has a runtime layout.</summary>
    public async Task<string> BuildCommandLineAsync(
        LaunchProfile profile, PlaceholderContext context, CancellationToken ct = default)
        => await BuildCommandLineAsync(profile, context, new PathsConfig(), options: null, ct)
            .ConfigureAwait(false);

    /// <summary>Build the command line through the same describe pipeline, against the caller's
    /// paths and launch options.</summary>
    public async Task<string> BuildCommandLineAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        CancellationToken ct = default)
    {
        var config = await DescribeLaunchAsync(profile, context, paths, options, ct)
            .ConfigureAwait(false);
        return _processLauncher.BuildCommandLine(config);
    }

    /// <summary>A profile that names the loader's unprocessed artifacts cannot be launched by
    /// ReLib: no patched client or generated libraries exist yet. Both the describe and launch
    /// paths call this before side effects, so a refusal cannot follow a pre-launch hook.
    /// <para>The install pipeline runs the processors; once their key output exists the same
    /// profile launches normally. <see cref="LaunchOptions.AllowPreinstalledLoader"/> remains the
    /// escape hatch for a loader installed by its own installer into this layout.</para></summary>
    private static void EnsureLaunchable(
        LaunchProfile profile,
        LaunchOptions? options,
        PlaceholderContext context,
        PathsConfig paths)
    {
        if (!profile.RequiresInstallerProcessing || options?.AllowPreinstalledLoader == true)
            return;

        if (profile.Installer is { } installer)
        {
            var gameDir = Path.GetFullPath(context.GamePaths.GameDirectory);
            var libraryDir = Path.GetFullPath(
                context.GamePaths.LibraryDirectory ?? Path.Combine(gameDir, "libraries"));
            if (InstallerProcessorPlanner.IsPrepared(installer, gameDir, libraryDir))
            {
                return;
            }
        }

        throw new LoaderInstallationRequiredException(
            $"The loader profile '{profile.MainClass}' requires its official installer's " +
            "processors to run once before launch (Forge/NeoForge 1.13+). Call InstallAsync for " +
            "this profile so ReLib runs them, use the meta-launcher metadata source (ForgeWrapper " +
            "runs the installer at launch), or set LaunchOptions.AllowPreinstalledLoader after " +
            "running the official installer for this instance.");
    }

    /// <summary>The single Java path: explicit context path → ensure (when the profile declares
    /// a requirement) or locate → typed exception. Never a silent "java" fallback.</summary>
    private async Task<string> ResolveJavaPathAsync(
        LaunchProfile profile, PlaceholderContext context, PathsConfig paths, CancellationToken ct)
    {
        var javaReq = profile.JavaRequirement ?? new JavaRequirement();

        if (context.Runtime.JavaPath != null)
        {
            var inspected = await _javaService
                .InspectAsync(context.Runtime.JavaPath, javaReq, ct)
                .ConfigureAwait(false);
            return inspected.JavaPath;
        }

        var java = profile.JavaRequirement != null
            ? await _javaService.ResolveAsync(javaReq, paths, ct: ct).ConfigureAwait(false)
            : await _javaService.LocateAsync(javaReq, ct: ct).ConfigureAwait(false);

        _logger?.LogInformation("Resolved Java runtime: {JavaPath}", java.JavaPath);
        return java.JavaPath;
    }

    private ProcessLaunchConfig AssembleConfig(
        LaunchProfile profile, PlaceholderContext context, string javaPath, LaunchOptions? options)
    {
        // Resolve placeholders (classpath/module_path are late-bound — left for the pass below)
        var resolvedJvmArgs = _placeholderResolver.ResolveAll(profile.JvmArguments, context).ToList();
        var resolvedGameArgs = _placeholderResolver.ResolveAll(profile.GameArguments, context).ToList();

        _logger?.LogDebug("Resolved {GameCount} game args, {JvmCount} JVM args",
            resolvedGameArgs.Count, resolvedJvmArgs.Count);

        // Apply trait effects
        _traitHandler.Apply(profile.Traits, resolvedJvmArgs, resolvedGameArgs);

        if (context.Runtime.ExtraJvmArguments != null)
            resolvedJvmArgs.AddRange(context.Runtime.ExtraJvmArguments);
        if (context.Runtime.ExtraGameArguments != null)
            resolvedGameArgs.AddRange(context.Runtime.ExtraGameArguments);

        // Hand off to the tier strategy
        var strategy = _tierStrategies.Resolve(profile.Tier);
        _logger?.LogDebug("Using tier strategy: {TierStrategy}", strategy.GetType().Name);
        var invocation = strategy.Assemble(profile, context, resolvedJvmArgs, resolvedGameArgs);

        // One final substitution pass for the late-bound classpath/module-path tokens —
        // same partial-match semantics as the placeholder resolver, one mechanism.
        var jvm = SubstituteLateBound(invocation.JvmArguments, invocation.Classpath, invocation.ModulePath);
        var game = SubstituteLateBound(invocation.GameArguments, invocation.Classpath, invocation.ModulePath);

        return new ProcessLaunchConfig
        {
            JavaPath = javaPath,
            MainClass = invocation.MainClass,
            JvmArguments = jvm,
            GameArguments = game,
            WorkingDirectory = context.GamePaths.GameDirectory,
            CensorFilter = MergeCensorFilter(context),
            EnvironmentVariables = options?.Environment,
            OutputProgress = options?.OutputProgress,
            CaptureOutput = options?.CaptureOutput ?? true,
        };
    }

    /// <summary>The context builder seeds the filter, but a caller may assemble its own
    /// <see cref="PlaceholderContext"/>. The session token and UUID are known here regardless, so
    /// they are always added: an output sink or preview must not depend on the caller having
    /// remembered the filter.</summary>
    private static IReadOnlyDictionary<string, string>? MergeCensorFilter(PlaceholderContext context)
    {
        // Always copy: the context's filter is a read-only view, and a caller may have handed in
        // an IDictionary whose indexer throws. Mutation belongs to this local map alone.
        var filter = context.Runtime.CensorFilter is { Count: > 0 }
            ? new Dictionary<string, string>(context.Runtime.CensorFilter)
            : new Dictionary<string, string>();

        // A sentinel such as the offline token "0" is not a secret and must not be replaced
        // everywhere; only a value long enough to be an issued credential is auto-added.
        if (CensorPolicy.IsCredential(context.Player.AccessToken))
            filter[context.Player.AccessToken!] = "<access_token>";

        if (CensorPolicy.IsCredential(context.Player.Uuid))
            filter[context.Player.Uuid!] = "<uuid>";

        return filter.Count == 0 ? null : filter.AsReadOnly();
    }

    private static IReadOnlyList<string> SubstituteLateBound(
        IReadOnlyList<string> args, string? classpath, string? modulePath)
    {
        var result = new List<string>(args.Count);
        foreach (var arg in args)
        {
            // A whole-token ${module_path} with no module libraries is dropped (ModLauncher
            // semantic) rather than emitted as an empty string.
            if (arg == "${module_path}" && modulePath == null)
                continue;

            result.Add(LateBoundPlaceholders.Replace(arg, match => match.Groups["name"].Value switch
            {
                "classpath" => classpath ?? match.Value,
                "module_path" => modulePath ?? match.Value,
                _ => match.Value,
            }));
        }
        return result;
    }
}
