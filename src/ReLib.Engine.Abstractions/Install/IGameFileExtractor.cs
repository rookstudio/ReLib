using ReLib.Engine.Abstractions.Java;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Abstractions.Install;

/// <summary>Converts a resolved LaunchProfile into a flat list of GameFileEntry items
/// ready for the IGameInstaller pipeline.</summary>
public interface IGameFileExtractor
{
    /// <summary>Extract ALL downloadable files for a profile in one pass.</summary>
    Task<List<GameFileEntry>> ExtractAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        JavaRuntimeInfo? javaInfo,
        HttpClient http,
        CancellationToken ct);

    /// <summary>Reconstruct virtual assets for legacy versions (pre-1.6).
    /// Copies asset objects to flat filenames under virtual/{version}/legacy so the game can find them
    /// by their original path names instead of the hash-based layout. Each version gets its own
    /// virtual subdirectory to prevent cross-version file conflicts.</summary>
    Task ReconstructVirtualAssetsAsync(
        string assetsDir,
        string? assetIndexId,
        string version,
        CancellationToken ct = default);
}
