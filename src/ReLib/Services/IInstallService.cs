using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Profiles;
namespace ReLib.Services;

/// <summary>Downloads and extracts game files for a resolved profile.</summary>
interface IInstallService
{
    /// <summary>Download all game files (libraries, assets, client jar, Java runtime)
    /// for a resolved profile. Creates directories, runs the install pipeline,
    /// and reconstructs virtual assets for legacy versions.</summary>
    Task InstallAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        InstallOptions? options,
        IProgress<FileProgress>? fileProgress,
        IProgress<ByteProgress>? byteProgress,
        CancellationToken ct);

    /// <summary>Describe the game-file install as a pure <see cref="InstallPlan"/> without
    /// downloading game files — for a caller that materialises them through its own effect system.
    /// Reads and caches the asset index on disk (the object list needs it), like the install path.</summary>
    Task<InstallPlan> DescribeInstallAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        string? assetIndexCacheDir = null,
        CancellationToken ct = default);

    /// <summary>Describe the native sources of a profile without reading its asset index.</summary>
    IReadOnlyList<NativeLibrarySource> DescribeNatives(
        LaunchProfile profile,
        PathsConfig paths,
        string gameDirectory);
}
