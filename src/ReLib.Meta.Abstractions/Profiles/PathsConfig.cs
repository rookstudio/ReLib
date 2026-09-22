namespace ReLib.Meta.Abstractions.Profiles;

/// <summary>Filesystem path configuration with platform-aware defaults.</summary>
/// <remarks>Every directory is independently overridable, so several instances can share one
/// download store: point <see cref="AssetsDirectory"/>, <see cref="LibrariesDirectory"/> and
/// <see cref="RuntimeDirectory"/> at common paths while <see cref="GameDirectory"/> stays
/// per-instance — the layout official launchers use. Only <see cref="NativesDirectory"/> must
/// stay instance-local: natives are extracted per version and overwrite each other.</remarks>
public sealed record PathsConfig
{
    /// <summary>Directory for downloaded libraries. Default: "./libraries"</summary>
    public string LibrariesDirectory { get; init; } = "./libraries";

    /// <summary>Base directory for game instance. Default: "./minecraft/{version}" — resolved per-instance.</summary>
    public string? GameDirectory { get; init; }

    /// <summary>Assets directory (contains indexes/ and objects/). Default: "{GameDirectory}/assets"</summary>
    public string? AssetsDirectory { get; init; }

    /// <summary>Final instance-local directory where native libraries are extracted.
    /// Default: "{GameDirectory}/natives"</summary>
    public string? NativesDirectory { get; init; }

    /// <summary>Custom path to the client JAR. Default: "{GameDirectory}/{version}.jar"</summary>
    public string? ClientJarPath { get; init; }

    /// <summary>Directory for Java runtimes. Default: "{GameDirectory}/runtime"</summary>
    public string? RuntimeDirectory { get; init; }

    /// <summary>Custom metadata cache directory for IMetaSource disk caching.
    /// If null, defaults to "{LibrariesDirectory}/.cache/meta" for backward compatibility.</summary>
    public string? MetadataCacheDirectory { get; init; }

    /// <summary>Platform-specific defaults (~/.minecraft on Linux, %appdata%/.minecraft on Windows,
    /// ~/Library/Application Support/minecraft on macOS).</summary>
    public static PathsConfig GetPlatformDefaults()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string mcDir;
        if (OperatingSystem.IsWindows())
            mcDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
        else if (OperatingSystem.IsMacOS())
            mcDir = Path.Combine(home, "Library", "Application Support", "minecraft");
        else
            mcDir = Path.Combine(home, ".minecraft");

        return new PathsConfig
        {
            GameDirectory = mcDir,
            AssetsDirectory = Path.Combine(mcDir, "assets"),
            NativesDirectory = Path.Combine(mcDir, "natives"),
            LibrariesDirectory = Path.Combine(mcDir, "libraries"),
            RuntimeDirectory = Path.Combine(mcDir, "runtime"),
        };
    }

    // ── Path helpers ────────────────────────────────────────

    /// <summary>Path to the version-specific client JAR.</summary>
    public string GetVersionJarPath(string version) =>
        Path.Combine(GameDirectory ?? Path.Combine(Environment.CurrentDirectory, "minecraft", version),
            $"{version}.jar");

    /// <summary>Path to the asset index JSON file.</summary>
    public string GetAssetsIndexPath(string assetId) =>
        Path.Combine(AssetsDirectory ?? "", "indexes", $"{assetId}.json");

    /// <summary>Directory containing asset objects (hash-prefixed subdirectories).</summary>
    public string GetAssetObjectPath() =>
        Path.Combine(AssetsDirectory ?? "", "objects");

    /// <summary>Resolve the final instance-local directory for extracted native libraries.</summary>
    public string GetNativesPath(string version) =>
        NativesDirectory
        ?? Path.Combine(
            GameDirectory ?? Path.Combine(Environment.CurrentDirectory, "minecraft", version),
            "natives");

    /// <summary>Path to the runtime directory for Java installations.</summary>
    public string GetRuntimePath() =>
        RuntimeDirectory ?? Path.Combine(GameDirectory ?? "", "runtime");
}
