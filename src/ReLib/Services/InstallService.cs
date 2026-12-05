using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Installer;
using ReLib.Engine.Launch;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Services;

/// <summary>Downloads and extracts game files using the IGameInstaller pipeline.
/// Java is pre-warmed through the shared Java step — the same module the launch path uses,
/// with the same failure semantic.</summary>
sealed class InstallService : IInstallService
{
    private readonly IGameFileExtractor _extractor;
    private readonly IGameInstaller _installer;
    private readonly IJavaRuntimeService _javaService;
    private readonly HttpClient _http;
    private readonly ILogger? _logger;

    public InstallService(
        IGameFileExtractor extractor,
        IGameInstaller installer,
        IJavaRuntimeService javaService,
        HttpClient http,
        ILogger<InstallService>? logger = null)
    {
        _extractor = extractor ?? throw new ArgumentNullException(nameof(extractor));
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
        _javaService = javaService ?? throw new ArgumentNullException(nameof(javaService));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _logger = logger;
    }

    public async Task InstallAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        InstallOptions? options,
        IProgress<FileProgress>? fileProgress,
        IProgress<ByteProgress>? byteProgress,
        CancellationToken ct)
    {
        PathUtils.EnsureDirectories(paths, version);

        // Java pre-warm: ensure a runtime is available so the extractor can include its files.
        // Optional at install time — a failure here does not abort the game-file install;
        // the launch path re-attempts the same Java step and surfaces any failure there.
        JavaRuntimeInfo? javaInfo = null;
        if (profile.JavaRequirement != null)
        {
            try
            {
                var java = await _javaService.ResolveAsync(
                    profile.JavaRequirement, paths, fileProgress, byteProgress, ct)
                    .ConfigureAwait(false);
                javaInfo = java.Component;
            }
            catch (JavaRuntimeNotFoundException ex)
            {
                _logger?.LogWarning(ex,
                    "Java runtime unavailable at install time; launch will resolve it.");
            }
        }

        // Extract all files
        var files = await _extractor.ExtractAsync(profile, version, paths, javaInfo, _http, ct)
            .ConfigureAwait(false);

        // Download everything
        await _installer.InstallAsync(files, options, fileProgress, byteProgress, ct)
            .ConfigureAwait(false);

        // Extract native .so/.dll/.dylib files from downloaded classifier JARs.
        // MUST run after InstallAsync so the JARs exist on disk for extraction.
        var gameDir = PathUtils.ResolveGameDir(paths, version);
        var nativesDir = PathUtils.ResolveNativesDir(paths, gameDir);
        var libDir = PathUtils.ResolveLibrariesDir(paths, gameDir);
        await GameFileExtractor.ExtractNativesAsync(profile, libDir, nativesDir, ct)
            .ConfigureAwait(false);

        // Materialise assets under their original names for the pre-1.8 layouts. The extractor
        // re-reads the index to pick the destination, and no-ops on the modern layout.
        if (LegacyAssetIndex.IsLegacy(profile.AssetIndex))
        {
            var assetsDir = PathUtils.ResolveAssetsDir(paths, gameDir);
            await _extractor.MaterializeLegacyAssetsAsync(assetsDir, profile.AssetIndex!.Id, gameDir, ct)
                .ConfigureAwait(false);
        }
    }

    public Task<InstallPlan> DescribeInstallAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        string? assetIndexCacheDir = null,
        CancellationToken ct = default)
        => _extractor.DescribeInstallAsync(profile, version, paths, _http, assetIndexCacheDir, ct);

    /// <inheritdoc />
    public IReadOnlyList<NativeLibrarySource> DescribeNatives(
        LaunchProfile profile,
        PathsConfig paths,
        string gameDirectory)
        => _extractor.DescribeNatives(profile, paths, gameDirectory);
}
