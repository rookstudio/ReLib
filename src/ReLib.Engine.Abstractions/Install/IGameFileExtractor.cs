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

    /// <summary>Describe the profile's game-file install as a pure, transcribable
    /// <see cref="InstallPlan"/> (relative paths, digests, native-extraction and legacy-asset
    /// actions) — for a caller that materialises files through its own effect system instead of
    /// letting ReLib download them. Java runtime files are excluded (see
    /// <see cref="Java.JavaRuntimePlan"/>).
    ///
    /// <para>Not a fork of <see cref="ExtractAsync"/>: it runs the same enumeration and reads the
    /// same asset index, then relativises every path against the game directory implied by
    /// <paramref name="paths"/>. Like <see cref="ExtractAsync"/> it fetches and caches the asset
    /// index (the object list cannot be derived from the profile alone) and network reach to it.
    /// <paramref name="assetIndexCacheDir"/> is where that index is fetched and cached; when given
    /// it is a cache outside the install target, so a describe call writes nothing into the world
    /// while the plan's paths stay anchored at the game directory. When null the index caches under
    /// the assets directory, like the install path.</para></summary>
    Task<InstallPlan> DescribeInstallAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        HttpClient http,
        string? assetIndexCacheDir = null,
        CancellationToken ct = default);

    /// <summary>Describe the native classifier jars one profile contributes on this platform,
    /// without reading the asset index or downloading anything. Both metadata shapes are covered:
    /// a legacy per-OS <c>natives</c> map and a modern standalone <c>:natives-&lt;platform&gt;</c>
    /// library. Every result names a file the matching install description also lists; a caller
    /// that derives a content-addressed native target from these sources and a plan from
    /// <see cref="DescribeInstallAsync"/> sees one selection, not two.</summary>
    IReadOnlyList<NativeLibrarySource> DescribeNatives(
        LaunchProfile profile,
        PathsConfig paths,
        string gameDirectory)
        => throw new NotSupportedException(
            "This IGameFileExtractor implementation predates native description support.");

    /// <summary>Materialise asset objects under their original names for the pre-1.8 layouts.
    /// A <c>legacy</c> index ("virtual") is copied to <c>assets/virtual/&lt;index-id&gt;/</c>; a
    /// <c>pre-1.6</c> index ("map_to_resources") is copied to <c>&lt;gameDir&gt;/resources/</c>,
    /// which is where those clients look. A no-op for the modern hash-based layout.</summary>
    /// <param name="assetsDir">Absolute path to the assets root.</param>
    /// <param name="assetIndexId">Asset index id, e.g. <c>"legacy"</c> or <c>"pre-1.6"</c>.</param>
    /// <param name="gameDir">Absolute path to the game directory.</param>
    /// <param name="ct">Cancellation token.</param>
    Task MaterializeLegacyAssetsAsync(
        string assetsDir,
        string? assetIndexId,
        string gameDir,
        CancellationToken ct = default);
}
