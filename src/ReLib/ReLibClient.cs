using Microsoft.Extensions.Logging;
using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Install;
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
/// Thin facade delegating to internal services.</summary>
public sealed class ReLibClient : IDisposable
{
    private readonly DependencyGraphResolver _resolver;
    private readonly ProfileMerger _merger;
    private readonly IInstallService _install;
    private readonly ILaunchExecutor _launch;
    private readonly IAuthService _auth;
    private readonly IContextBuilder _contextBuilder;
    private readonly HttpClient _http;
    private readonly PathsConfig _paths;
    private readonly LaunchConfig _launchConfig;
    private readonly AuthConfig _authConfig;
    private readonly ILogger? _logger;
    private readonly bool _ownsHttpClient;

    internal ReLibClient(
        DependencyGraphResolver resolver,
        ProfileMerger merger,
        IInstallService install,
        ILaunchExecutor launch,
        IAuthService auth,
        IContextBuilder contextBuilder,
        HttpClient http,
        PathsConfig paths,
        LaunchConfig launchConfig,
        AuthConfig authConfig,
        ILogger<ReLibClient>? logger = null,
        bool ownsHttpClient = false)
    {
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _merger = merger ?? throw new ArgumentNullException(nameof(merger));
        _install = install ?? throw new ArgumentNullException(nameof(install));
        _launch = launch ?? throw new ArgumentNullException(nameof(launch));
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _contextBuilder = contextBuilder ?? throw new ArgumentNullException(nameof(contextBuilder));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _launchConfig = launchConfig ?? throw new ArgumentNullException(nameof(launchConfig));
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
        };
    }

    /// <summary>Resolve metadata without downloading anything.</summary>
    public async Task<LaunchProfile> ResolveAsync(string uid, string version,
        EvaluationContext? ctx = null, CancellationToken ct = default)
    {
        var root = new MetaComponentRef { Uid = uid, Version = version };
        var result = await _resolver.ResolveAsync([root], ct).ConfigureAwait(false);
        return _merger.Merge(result.Components, ctx);
    }

    /// <summary>Resolve metadata from multiple root components.</summary>
    public async Task<LaunchProfile> ResolveAsync(
        IReadOnlyList<MetaComponentRef> roots,
        EvaluationContext? ctx = null,
        CancellationToken ct = default)
    {
        var result = await _resolver.ResolveAsync(roots, ct).ConfigureAwait(false);
        return _merger.Merge(result.Components, ctx);
    }

    /// <summary>Full install pipeline: resolve, extract, and download everything.</summary>
    public async Task<LaunchProfile> InstallAsync(string uid, string version,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        EvaluationContext? ctx = null,
        CancellationToken ct = default)
    {
        var profile = await ResolveAsync(uid, version, ctx, ct).ConfigureAwait(false);
        await _install.InstallAsync(profile, version, _paths,
            fileProgress, byteProgress, ct).ConfigureAwait(false);
        return profile;
    }

    /// <summary>Full install pipeline from multiple root components.</summary>
    public async Task<LaunchProfile> InstallAsync(
        IReadOnlyList<MetaComponentRef> roots,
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

        await _install.InstallAsync(profile, version, _paths,
            fileProgress, byteProgress, ct).ConfigureAwait(false);
        return profile;
    }

    /// <summary>Resolve an authentication session from configuration:
    /// pre-configured session → authenticator (silent, then interactive) → offline fallback.
    /// Never returns null — falls back to an offline session.</summary>
    public Task<AuthSession> ResolveSessionAsync(CancellationToken ct = default)
    {
        return _auth.ResolveSessionAsync(_authConfig, ct);
    }

    /// <summary>Build a fully populated PlaceholderContext from config and an already-resolved
    /// session. Produce the session with <see cref="ResolveSessionAsync(CancellationToken)"/>.</summary>
    public Task<PlaceholderContext> BuildContextAsync(
        LaunchProfile profile,
        AuthSession session,
        string version,
        CancellationToken ct = default)
    {
        var options = new ContextBuilderOptions
        {
            MaxMemory = _launchConfig.Memory.Maximum,
            InitialMemory = _launchConfig.Memory.Initial,
            WindowWidth = _launchConfig.Window.Width,
            WindowHeight = _launchConfig.Window.Height,
            Fullscreen = _launchConfig.Window.Fullscreen,
            ServerAddress = _launchConfig.Server.Address,
            ServerPort = _launchConfig.Server.Port,
        };

        return _contextBuilder.BuildContext(
            profile, _paths, version, session, options, ct);
    }

    /// <summary>Dispose owned resources (HttpClient if auto-created).</summary>
    public void Dispose()
    {
        if (_ownsHttpClient)
            _http.Dispose();
    }

    /// <summary>Launch the game with resolved profile and context.
    /// With <see langword="false"/> for <paramref name="waitForExit"/> the process is started
    /// detached — it inherits the console and outlives this client/process.</summary>
    public async Task<ProcessResult> LaunchAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        CancellationToken ct = default,
        bool waitForExit = true)
    {
        return await _launch.LaunchAsync(profile, context, ct, waitForExit).ConfigureAwait(false);
    }

    /// <summary>Build command line without launching (for --print mode).</summary>
    public string BuildCommandLine(LaunchProfile profile, PlaceholderContext context)
    {
        return _launch.BuildCommandLine(profile, context);
    }
}
