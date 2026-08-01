using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Abstractions.Traits;
using ReLib.Engine.Traits;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Launch.Tiers;
using ReLib.Engine.Placeholders;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Launch;

/// <summary>The Launch module: owns the whole launch story — the Java step (ensure + locate as
/// one path), placeholder expansion, trait application, tier dispatch, and process start, plus
/// pre/post shell hooks. Both public members run the same pipeline, so the printed command
/// line never diverges from a real launch.
///
/// Constructed once per client with the stable configuration; the caller hands it a resolved
/// <see cref="LaunchProfile"/> and a pure <see cref="PlaceholderContext"/>.</summary>
public sealed class LaunchExecutor : ILaunchExecutor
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
    private readonly PathsConfig _paths;
    private readonly string? _preLaunchCommand;
    private readonly string? _postExitCommand;
    private readonly ILogger? _logger;

    /// <param name="javaService">Java runtime resolution service.</param>
    /// <param name="processLauncher">Process launcher.</param>
    /// <param name="shellRunner">Shell runner for pre/post hooks.</param>
    /// <param name="placeholderResolver">Placeholder resolver.</param>
    /// <param name="traitHandler">Trait applier.</param>
    /// <param name="tierStrategies">Tier → strategy table.</param>
    /// <param name="paths">Filesystem paths.</param>
    /// <param name="preLaunchCommand">Optional pre-launch shell command.</param>
    /// <param name="postExitCommand">Optional post-exit shell command.</param>
    /// <param name="logger">Optional logger.</param>
    public LaunchExecutor(
        IJavaRuntimeService javaService,
        IProcessLauncher processLauncher,
        IShellCommandRunner shellRunner,
        PlaceholderResolver placeholderResolver,
        ITraitHandler traitHandler,
        ILaunchTierStrategies tierStrategies,
        PathsConfig paths,
        string? preLaunchCommand = null,
        string? postExitCommand = null,
        ILogger<LaunchExecutor>? logger = null)
    {
        _javaService = javaService ?? throw new ArgumentNullException(nameof(javaService));
        _processLauncher = processLauncher ?? throw new ArgumentNullException(nameof(processLauncher));
        _shellRunner = shellRunner ?? throw new ArgumentNullException(nameof(shellRunner));
        _placeholderResolver = placeholderResolver ?? throw new ArgumentNullException(nameof(placeholderResolver));
        _traitHandler = traitHandler ?? throw new ArgumentNullException(nameof(traitHandler));
        _tierStrategies = tierStrategies ?? throw new ArgumentNullException(nameof(tierStrategies));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _preLaunchCommand = preLaunchCommand;
        _postExitCommand = postExitCommand;
        _logger = logger;
    }

    /// <summary>Run the full launch pipeline: hooks, Java step, assembly, process start.</summary>
    public async Task<ProcessResult> LaunchAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        CancellationToken ct = default,
        bool waitForExit = true)
    {
        _logger?.LogInformation("Launching profile tier={Tier} mainClass={MainClass}",
            profile.Tier, profile.MainClass);

        // Pre-launch hook
        if (_preLaunchCommand != null)
        {
            var preResult = await _shellRunner.RunAsync(
                _preLaunchCommand, context.GamePaths.GameDirectory, ct).ConfigureAwait(false);
            if (preResult.ExitCode != 0)
                throw new InvalidOperationException(
                    $"Pre-launch command failed with exit code {preResult.ExitCode}");
        }

        var javaPath = await ResolveJavaPathAsync(profile, context, ct).ConfigureAwait(false);
        var config = AssembleConfig(profile, context, javaPath);

        var result = await _processLauncher.RunAsync(config, ct, waitForExit).ConfigureAwait(false);

        // Post-exit hook (skipped for detached launches — the game is still running)
        if (_postExitCommand != null && waitForExit)
        {
            await _shellRunner.RunAsync(
                _postExitCommand, context.GamePaths.GameDirectory, ct).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Build the command line for verification without executing.</summary>
    public string BuildCommandLine(LaunchProfile profile, PlaceholderContext context)
    {
        var javaPath = ResolveJavaPathAsync(profile, context, CancellationToken.None)
            .GetAwaiter().GetResult();
        var config = AssembleConfig(profile, context, javaPath);
        return _processLauncher.BuildCommandLine(config);
    }

    /// <summary>The single Java path: explicit context path → ensure (when the profile declares
    /// a requirement) or locate → typed exception. Never a silent "java" fallback.</summary>
    private async Task<string> ResolveJavaPathAsync(
        LaunchProfile profile, PlaceholderContext context, CancellationToken ct)
    {
        if (context.Runtime.JavaPath != null)
            return context.Runtime.JavaPath;

        var javaReq = profile.JavaRequirement ?? new JavaRequirement();

        var java = profile.JavaRequirement != null
            ? await _javaService.ResolveAsync(javaReq, _paths, ct: ct).ConfigureAwait(false)
            : await _javaService.LocateAsync(javaReq, ct: ct).ConfigureAwait(false);

        _logger?.LogInformation("Resolved Java runtime: {JavaPath}", java.JavaPath);
        return java.JavaPath;
    }

    private ProcessLaunchConfig AssembleConfig(
        LaunchProfile profile, PlaceholderContext context, string javaPath)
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
        var strategy = _tierStrategies.For(profile.Tier);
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
            CensorFilter = context.Runtime.CensorFilter,
        };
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
