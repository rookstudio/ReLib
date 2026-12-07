using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Installer;
using ReLib.Engine.Installer.Installers;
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
    private readonly InstallerProcessorExecutor _processorExecutor;
    private readonly ILogger? _logger;

    public InstallService(
        IGameFileExtractor extractor,
        IGameInstaller installer,
        IJavaRuntimeService javaService,
        HttpClient http,
        IInstallerProcessorRunner processorRunner,
        ILogger<InstallService>? logger = null)
    {
        _extractor = extractor ?? throw new ArgumentNullException(nameof(extractor));
        _installer = installer ?? throw new ArgumentNullException(nameof(installer));
        _javaService = javaService ?? throw new ArgumentNullException(nameof(javaService));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _processorExecutor = new InstallerProcessorExecutor(
            processorRunner ?? throw new ArgumentNullException(nameof(processorRunner)), logger);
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
        var gameDir = PathUtils.ResolveGameDir(paths, version);

        // A pipeline install gets the per-game-dir cache so a second run trusts files it already
        // verified instead of hashing the whole library again. A caller can point it elsewhere or
        // pass an empty string to opt out; a direct ParallelGameInstaller call with null is cacheless.
        options ??= new InstallOptions();
        if (options.VerificationCachePath is null)
        {
            options = options with
            {
                VerificationCachePath = Path.Combine(gameDir, ".relib", "verified-files.json"),
            };
        }

        // Java pre-warm: ensure a runtime is available so the extractor can include its files and
        // so official installer processors can run. A failure is tolerated for a plain game file
        // install (the launch path re-attempts the same step), but not for a loader profile whose
        // processors are the point of the install.
        JavaRuntimeInfo? javaInfo = null;
        string? javaPath = null;
        if (profile.JavaRequirement != null || profile.Installer != null)
        {
            try
            {
                var java = await _javaService.ResolveAsync(
                    profile.JavaRequirement ?? new JavaRequirement(),
                    paths, fileProgress, byteProgress, ct)
                    .ConfigureAwait(false);
                javaInfo = java.Component;
                javaPath = java.JavaPath;
            }
            catch (JavaRuntimeNotFoundException ex)
            {
                if (profile.Installer != null)
                    throw; // processors cannot run without Java; fail the install loudly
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

        var libDir = PathUtils.ResolveLibrariesDir(paths, gameDir);

        // Forge/NeoForge 1.13+ profiles reference artifacts only their official installer
        // produces. Run those processors once (idempotent) before anything launches.
        if (profile.Installer is { } installer)
        {
            if (javaPath == null)
            {
                throw new JavaRuntimeNotFoundException(
                    "The loader installer processors require a Java runtime, but none was resolved.");
            }

            var installerJar = Path.GetFullPath(
                LibraryPathResolver.ResolveLocalPath(installer.InstallerJar, libDir));
            await _processorExecutor.InstallAsync(
                installer, gameDir, libDir, version, javaPath, installerJar, ct)
                .ConfigureAwait(false);
        }

        // Extract native .so/.dll/.dylib files from downloaded classifier JARs.
        // MUST run after InstallAsync so the JARs exist on disk for extraction.
        var nativesDir = PathUtils.ResolveNativesDir(paths, gameDir);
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
