using Microsoft.Extensions.Logging;
using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Evaluation;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Resolution.Graph;
using ReLib.Meta.Resolution.Merging;
using ReLib.Services;

namespace ReLib;

/// <summary>Entry point for ReLib. Resolve, install, and launch Minecraft.
/// Thin facade delegating to internal services. Structural configuration is fixed at
/// construction (<see cref="ReLibClientOptions"/>); per-operation knobs
/// (<see cref="InstallOptions"/>, <see cref="LaunchOptions"/>, <see cref="PathsConfig"/>)
/// are supplied per call so the caller decides freshness.</summary>
public sealed class ReLibClient : IDisposable
{
    private readonly DependencyGraphResolver _resolver;
    private readonly ProfileMerger _merger;
    private readonly IInstallService _install;
    private readonly ILaunchExecutor _launch;
    private readonly IJavaRuntimeService _java;
    private readonly IAuthService _auth;
    private readonly IContextBuilder _contextBuilder;
    private readonly HttpClient _http;
    private readonly AuthConfig _authConfig;
    private readonly ILogger? _logger;
    private readonly bool _ownsHttpClient;

    internal ReLibClient(
        DependencyGraphResolver resolver,
        ProfileMerger merger,
        IInstallService install,
        ILaunchExecutor launch,
        IJavaRuntimeService java,
        IAuthService auth,
        IContextBuilder contextBuilder,
        HttpClient http,
        AuthConfig authConfig,
        ILogger<ReLibClient>? logger = null,
        bool ownsHttpClient = false)
    {
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _merger = merger ?? throw new ArgumentNullException(nameof(merger));
        _install = install ?? throw new ArgumentNullException(nameof(install));
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
        _java = java ?? throw new ArgumentNullException(nameof(java));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _contextBuilder = contextBuilder ?? throw new ArgumentNullException(nameof(contextBuilder));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _authConfig = authConfig ?? throw new ArgumentNullException(nameof(authConfig));
        _logger = logger;
        _ownsHttpClient = ownsHttpClient;
    }

    /// <summary>Create an evaluation context for the current OS and platform.
    /// Reads the OS name and architecture from the <see cref="Platform"/> module
    /// (Mojang conventions: <c>"linux"</c>, <c>"windows"</c>, <c>"osx"</c>/<c>"osx-arm64"</c>).</summary>
    public static EvaluationContext CreateDefaultEvaluationContext()
    {
        return new EvaluationContext
        {
            OsName = Platform.OsName,
            OsArch = Platform.ArchName,
            OsVersion = Platform.OsVersion,
        };
    }

    /// <summary>Resolve metadata for one root component and merge it into a launch profile.
    /// No game files are downloaded — but the metadata itself still comes from the configured
    /// <see cref="IMetaSource"/>, so this call does reach the network unless that source is
    /// local or already cached.</summary>
    /// <exception cref="ComponentNotFoundException">The source has no component matching
    /// <paramref name="uid"/> at <paramref name="version"/>. A missing root is a hard error, never
    /// a silent skip — dropping it would hand back a vanilla-only profile for a requested
    /// loader.</exception>
    public async Task<LaunchProfile> ResolveAsync(string uid, string version,
        EvaluationContext? ctx = null, CancellationToken ct = default)
    {
        var root = new MetaComponentRef { Uid = uid, Version = version };
        var result = await _resolver.ResolveAsync([root], ct).ConfigureAwait(false);
        return _merger.Merge(result.Components, ctx);
    }

    /// <summary>Resolve metadata from multiple root components — the game plus a loader, plus
    /// whatever they pull in — and merge them into one profile by component order. As with the
    /// single-root overload, no game files are downloaded and the metadata still comes from the
    /// configured <see cref="IMetaSource"/>.</summary>
    /// <exception cref="ComponentNotFoundException">The source has no component matching one of
    /// <paramref name="roots"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="roots"/> is empty: resolution yields no
    /// components and there is nothing to merge into a profile.</exception>
    public async Task<LaunchProfile> ResolveAsync(
        IReadOnlyList<MetaComponentRef> roots,
        EvaluationContext? ctx = null,
        CancellationToken ct = default)
    {
        var result = await _resolver.ResolveAsync(roots, ct).ConfigureAwait(false);
        return _merger.Merge(result.Components, ctx);
    }

    /// <summary>Full install pipeline: resolve, extract, and download everything.
    /// Returns the merged profile — useful as the input to <see cref="BuildContextAsync"/>.
    ///
    /// <para>Java is pre-warmed here but is not required to succeed: a runtime that cannot be
    /// provisioned is logged and the game files install regardless, because the launch path runs
    /// the same Java step and is the place that reports the failure. A completed install therefore
    /// does not by itself promise that <c>LaunchAsync(profile, …)</c> will find a JVM.</para></summary>
    /// <exception cref="ComponentNotFoundException">The source has no component matching
    /// <paramref name="uid"/> at <paramref name="version"/>.</exception>
    public async Task<LaunchProfile> InstallAsync(string uid, string version,
        PathsConfig paths,
        InstallOptions? options = null,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        EvaluationContext? ctx = null,
        CancellationToken ct = default)
    {
        var profile = await ResolveAsync(uid, version, ctx, ct).ConfigureAwait(false);
        await _install.InstallAsync(profile, version, paths, options,
            fileProgress, byteProgress, ct).ConfigureAwait(false);
        return profile;
    }

    /// <summary>Full install pipeline from multiple root components.
    /// Returns the merged profile — useful as the input to <see cref="BuildContextAsync"/>.
    /// Java is pre-warmed on a best-effort basis, exactly as in the single-root overload.</summary>
    /// <exception cref="ComponentNotFoundException">The source has no component matching one of
    /// <paramref name="roots"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="roots"/> does not contain the Minecraft
    /// component (<see cref="WellKnownUids.Minecraft"/>), or is empty. The version the install
    /// writes under is read off that component, not off <c>roots[0]</c> — root order is the
    /// caller's business.</exception>
    public async Task<LaunchProfile> InstallAsync(
        IReadOnlyList<MetaComponentRef> roots,
        PathsConfig paths,
        InstallOptions? options = null,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        EvaluationContext? ctx = null,
        CancellationToken ct = default)
    {
        var profile = await ResolveAsync(roots, ctx, ct).ConfigureAwait(false);

        // Use version from the Minecraft component (roots[0] order is caller-dependent).
        var mcRoot = roots.FirstOrDefault(r => r.Uid == WellKnownUids.Minecraft);
        if (mcRoot == null)
            throw new ArgumentException(
                $"Root components must include the Minecraft component (uid '{WellKnownUids.Minecraft}').",
                nameof(roots));
        var version = mcRoot.Version;

        await _install.InstallAsync(profile, version, paths, options,
            fileProgress, byteProgress, ct).ConfigureAwait(false);
        return profile;
    }

    /// <summary>Describe the managed Java runtime needed by a profile without downloading any
    /// runtime artifact or writing to disk. The description carries publisher URLs, digests, exact
    /// sizes, confined paths, executable metadata, and the tree projection recipe.</summary>
    /// <exception cref="JavaRuntimeNotFoundException">No configured source can produce a complete,
    /// verified runtime plan for the profile.</exception>
    public Task<JavaRuntimePlan> DescribeJavaAsync(
        LaunchProfile profile,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return _java.DescribeAsync(profile.JavaRequirement ?? new JavaRequirement(), ct);
    }

    /// <summary>Describe the game-file install for a resolved profile as a pure
    /// <see cref="InstallPlan"/> — relative paths, digests, and the native-extraction and
    /// legacy-asset actions — without downloading any game file. For a caller that materialises
    /// files through its own effect system rather than letting ReLib write them; the sibling of
    /// <see cref="DescribeJavaAsync"/> for game files (Java runtime files are excluded and remain
    /// <see cref="DescribeJavaAsync"/>'s domain).
    ///
    /// <para>Reads and caches the asset index to enumerate its objects — the object list cannot be
    /// derived from the profile alone — so it needs network reach to that index.
    /// <paramref name="assetIndexCacheDir"/> is where the index is fetched and cached: pass a cache
    /// directory outside the install target and the call writes nothing into the world (the plan's
    /// paths still anchor at the game directory). When null the index caches under the assets
    /// directory, exactly as the install path does.</para></summary>
    public Task<InstallPlan> DescribeInstallAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        string? assetIndexCacheDir = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);
        return _install.DescribeInstallAsync(profile, version, paths, assetIndexCacheDir, ct);
    }

    /// <summary>Describe the exact process invocation for a resolved profile without starting it.
    /// The caller gets the selected Java executable, the final JVM and game arguments, the working
    /// directory and the optional environment; handing that same <see cref="ProcessLaunchConfig"/>
    /// to <see cref="LaunchAsync(ProcessLaunchConfig, bool, CancellationToken)"/> starts exactly
    /// what was described. Java resolution is the same one the real launch performs, so a preview
    /// on a machine with a declared managed runtime inspects that runtime rather than silently
    /// substituting a different one.</summary>
    public Task<ProcessLaunchConfig> DescribeLaunchAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(paths);
        return _launch.DescribeLaunchAsync(profile, context, paths, options, ct);
    }

    /// <summary>Start an invocation returned by
    /// <see cref="DescribeLaunchAsync(LaunchProfile, PlaceholderContext, PathsConfig,
    /// LaunchOptions?, CancellationToken)"/> verbatim. No profile resolution, Java discovery,
    /// placeholder expansion or trait work is repeated, so an approved config is the config that
    /// starts. Pre/post hooks are not run on this path.</summary>
    public Task<ProcessResult> LaunchAsync(
        ProcessLaunchConfig config,
        bool waitForExit = true,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        return _launch.LaunchAsync(config, waitForExit, ct);
    }

    /// <summary>Describe the native classifier jars a profile contributes on this platform,
    /// without reading the asset index. The selection is the same one
    /// <see cref="DescribeInstallAsync"/> reports, so a caller that derives a native projection
    /// target here and materialises that plan reaches one source, not two.</summary>
    public IReadOnlyList<NativeLibrarySource> DescribeNatives(
        LaunchProfile profile,
        PathsConfig paths,
        string gameDirectory)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);
        return _install.DescribeNatives(profile, paths, gameDirectory);
    }

    /// <summary>Select an already-installed Java runtime for a profile. An explicit target is
    /// inspected exactly and never falls back; a missing target uses strict discovery.</summary>
    public Task<JavaRuntimeResolution> SelectJavaAsync(
        LaunchProfile profile,
        string? explicitJavaPath = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var requirement = profile.JavaRequirement ?? new JavaRequirement();
        return explicitJavaPath is null
            ? _java.LocateAsync(requirement, ct)
            : _java.InspectAsync(explicitJavaPath, requirement, ct);
    }

    /// <summary>Resolve an authentication session from configuration:
    /// <see cref="AuthConfig.Session"/> when one is set, otherwise
    /// <see cref="AuthConfig.Authenticator"/> — silent first, so a cached token is reused without
    /// prompting; an expired token is refreshed without prompting; interactive is the last resort.
    ///
    /// <para>There is no implicit offline fallback, and this is the member to wire error handling
    /// around: when neither path yields a usable session the call throws rather than handing back
    /// an offline account. A silent downgrade would turn "the Microsoft token expired" into a
    /// player who is quietly signed out — wrong skin, no realms, rejected by online-mode servers —
    /// while the launcher reports success. Offline play is opt-in: register an authenticator for it
    /// (<c>ReLib.Auth.Offline.OfflineAuthenticator</c>) and it becomes the configured path like any
    /// other.</para>
    ///
    /// <para>A pre-configured <see cref="AuthConfig.Session"/> is taken as-is and never falls
    /// through to the authenticator, so an expired one fails the call instead of being silently
    /// re-authenticated.</para></summary>
    /// <exception cref="SessionResolutionException">No valid session was produced: there is
    /// neither a pre-configured session nor an authenticator, or the pre-configured session is
    /// past <see cref="AuthSession.ExpiryUtc"/>, or both the silent and the interactive attempt
    /// failed. The authenticator's own non-cancellation exceptions do not propagate — each failed
    /// attempt falls through to the next and finally to this one. Cancellation requested through
    /// <paramref name="ct"/> propagates as <see cref="OperationCanceledException"/> immediately.</exception>
    public Task<AuthSession> ResolveSessionAsync(CancellationToken ct = default)
    {
        return _auth.ResolveSessionAsync(_authConfig, ct);
    }

    /// <summary>Build a fully populated PlaceholderContext from config and an already-resolved
    /// session. Produce the session with <see cref="ResolveSessionAsync(CancellationToken)"/>.
    /// <paramref name="paths"/> and per-call <paramref name="options"/> (memory/window/server)
    /// are supplied by the caller.
    ///
    /// <para>Not a pure builder: it creates the game, assets, natives and library directories
    /// under <paramref name="paths"/>, and for a pre-1.6 asset layout it writes the window size
    /// into <c>options.txt</c> in the game directory, because those versions read resolution from
    /// that file instead of <c>--width</c>/<c>--height</c>. An existing <c>options.txt</c> is left
    /// alone rather than overwritten, so a player's own settings survive. Natives extraction and
    /// legacy asset materialisation are <em>not</em> done here — those need the downloaded JARs
    /// on disk and run in <see cref="InstallAsync(string, string, PathsConfig, InstallOptions,
    /// IProgress{FileProgress}, IProgress{ByteProgress}, EvaluationContext,
    /// CancellationToken)"/>.</para></summary>
    public Task<PlaceholderContext> BuildContextAsync(
        LaunchProfile profile,
        AuthSession session,
        string version,
        PathsConfig paths,
        LaunchOptions? options = null,
        CancellationToken ct = default)
    {
        return _contextBuilder.BuildContext(profile, paths, version, session, options, ct);
    }

    /// <summary>Dispose owned resources (HttpClient if auto-created).</summary>
    public void Dispose()
    {
        if (_ownsHttpClient)
            _http.Dispose();
    }

    /// <summary>Launch the game with resolved profile and context.
    /// With <see langword="false"/> for <paramref name="waitForExit"/> the process is started
    /// detached — it inherits the console and outlives this client/process.
    /// <paramref name="paths"/> and per-call <paramref name="options"/> (pre/post hooks)
    /// are supplied by the caller.
    ///
    /// <para>A detached launch also drops <c>PostExitCommand</c>: nothing is waiting for the game
    /// to exit, so there is no moment at which to run it. Set it only alongside
    /// <paramref name="waitForExit"/> <see langword="true"/>, or it silently never fires. Stdout
    /// and stderr are likewise only captured when waiting — a detached child writes straight to the
    /// inherited console, because piping it and then not draining the pipe would block the game
    /// once the buffer filled.</para>
    ///
    /// <para>Java is resolved here, not taken on trust: unless the context already carries an
    /// explicit path this may install a runtime, and it fails loudly when it cannot rather than
    /// falling back to a bare <c>java</c> on <c>PATH</c>.</para></summary>
    /// <exception cref="ReLib.Engine.Abstractions.Java.JavaRuntimeNotFoundException">No Java
    /// runtime could be located or installed for the profile's requirement.</exception>
    /// <exception cref="InvalidOperationException"><c>PreLaunchCommand</c> exited non-zero. The
    /// game is not started — a failed pre-launch hook is treated as a veto, not a warning.
    /// </exception>
    public async Task<ProcessResult> LaunchAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        bool waitForExit = true,
        CancellationToken ct = default)
    {
        return await _launch.LaunchAsync(profile, context, paths, options, waitForExit, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Build the command line without launching, for <c>--print</c>-style output.
    ///
    /// <para>"Without launching" covers the JVM only. Everything up to the process start is the
    /// same pipeline <c>LaunchAsync(profile, …)</c> runs, Java resolution included — so on a machine
    /// with no suitable runtime this downloads and installs one, and throws when it cannot. That
    /// is deliberate: a printed command line naming a <c>java</c> binary that does not exist would
    /// be worse than a failure. Note it resolves Java against default <see cref="PathsConfig"/>
    /// values rather than the ones a real launch would pass, so the runtime named here can differ
    /// from the one <c>LaunchAsync(profile, …)</c> picks.</para>
    ///
    /// <para>The returned text is a display form: the context's censor filter is applied, so an
    /// access token in an argument appears as its replacement. <see cref="DescribeLaunchAsync"/>
    /// returns the exact <see cref="ProcessLaunchConfig"/> when a caller needs the raw argv.</para></summary>
    /// <exception cref="ReLib.Engine.Abstractions.Java.JavaRuntimeNotFoundException">No Java
    /// runtime could be located or installed for the profile's requirement.</exception>
    public Task<string> BuildCommandLineAsync(LaunchProfile profile, PlaceholderContext context, CancellationToken ct = default)
        => _launch.BuildCommandLineAsync(profile, context, ct);

    /// <summary>Build the command line through the caller's own paths and launch options. This is
    /// the same assembly path as a real launch; the historical overload above keeps its
    /// empty-paths behavior for callers that only need a printout. The context's censor filter is
    /// applied to the returned preview.</summary>
    public Task<string> BuildCommandLineAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return _launch.BuildCommandLineAsync(profile, context, paths, options, ct);
    }
}
