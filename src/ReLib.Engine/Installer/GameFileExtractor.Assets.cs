using System.Text.Json;
using System.IO.Compression;

namespace ReLib.Engine.Installer;

using ReLib.Engine.Launch;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Install;


/// <summary>Asset extraction: downloads the asset index JSON, resolves individual asset entries,
/// and handles legacy virtual asset reconstruction for pre-1.6 Minecraft.</summary>
public sealed partial class GameFileExtractor
{
    /// <summary>Download the asset index and produce GameFileEntry items for each asset object.</summary>
    internal async Task<List<GameFileEntry>> ExtractAssetsAsync(
        LaunchProfile profile, PathsConfig paths, string version, HttpClient http, CancellationToken ct)
    {
        var assetIndex = profile.AssetIndex;
        if (assetIndex?.Url == null || assetIndex.Id == null)
            return [];

        var assetsDir = Path.GetFullPath(paths.AssetsDirectory
            ?? Path.Combine(PathUtils.ResolveGameDir(paths, version), "assets"));

        var indexesDir = Path.Combine(assetsDir, "indexes");
        var objectsDir = Path.Combine(assetsDir, "objects");

        Directory.CreateDirectory(indexesDir);
        Directory.CreateDirectory(objectsDir);

        // Download the asset index JSON
        var indexPath = Path.Combine(indexesDir, $"{assetIndex.Id}.json");
        var indexEntry = new GameFileEntry
        {
            Name = $"asset-index/{assetIndex.Id}",
            Path = indexPath,
            Url = assetIndex.Url,
            Hash = assetIndex.Sha1,
            Size = assetIndex.Size,
        };

        var entries = new List<GameFileEntry> { indexEntry };

        // Download the asset index, then parse it to extract individual asset files.
        // If the index is already cached on disk (matching SHA-1), skip download.
        if (File.Exists(indexPath) && assetIndex.Sha1 != null)
        {
            var existingSha1 = BitConverter.ToString(
                System.Security.Cryptography.SHA1.HashData(await File.ReadAllBytesAsync(indexPath, ct).ConfigureAwait(false))
            ).Replace("-", "").ToLowerInvariant();

            if (existingSha1 == assetIndex.Sha1)
            {
                // Index is up to date — parse cached version for asset entries
                // without re-downloading (which would require the IGameInstaller pipeline).
                if (TryParseAssetIndex(indexPath, objectsDir, out var cached))
                    entries.AddRange(cached);
            }
        }

        // Virtual assets for legacy (pre-1.6) versions
        if (assetIndex.Id is "legacy" or "pre-1.6")
        {
            // Parse the index to get object paths, then extract virtual assets
            var virtualDir = Path.Combine(assetsDir, "virtual", "legacy");
            Directory.CreateDirectory(virtualDir);

            if (TryParseAssetIndex(indexPath, objectsDir, out var virtualEntries))
                entries.AddRange(virtualEntries);
        }

        return entries;
    }

    /// <summary>Reconstruct virtual assets for legacy versions (pre-1.6).
    /// Copies asset objects to flat filenames under virtual/{version}/legacy so the game can find them
    /// by their original path names instead of the hash-based layout. Each version gets its own
    /// virtual subdirectory to prevent cross-version file conflicts.</summary>
    public static async Task ReconstructVirtualAssetsAsync(
        string assetsDir, string? assetIndexId, string version, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(assetIndexId))
            return;

        var indexesDir = Path.Combine(assetsDir, "indexes");
        var objectsDir = Path.Combine(assetsDir, "objects");
        var virtualDir = Path.Combine(assetsDir, "virtual", version, "legacy");

        if (!Directory.Exists(objectsDir))
            return;

        var indexPath = Path.Combine(indexesDir, $"{assetIndexId}.json");
        if (!File.Exists(indexPath))
            return;

        // Parse the asset index
        AssetIndexJson? index;
        try
        {
            var json = await File.ReadAllTextAsync(indexPath, ct).ConfigureAwait(false);
            index = JsonSerializer.Deserialize<AssetIndexJson>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (index?.Objects == null)
            return;

        Directory.CreateDirectory(virtualDir);

        foreach (var (key, value) in index.Objects)
        {
            if (string.IsNullOrEmpty(value?.Hash))
                continue;

            var objectPath = Path.Combine(objectsDir, value.Hash[..2], value.Hash);
            var virtualPath = Path.Combine(virtualDir, key);

            var virtualFileDir = Path.GetDirectoryName(virtualPath);
            if (virtualFileDir != null)
                Directory.CreateDirectory(virtualFileDir);

            if (File.Exists(objectPath) && !File.Exists(virtualPath))
            {
                try
                {
                    File.Copy(objectPath, virtualPath, overwrite: false);
                }
                catch (IOException)
                {
                    // Race condition with another process — skip
                }
                catch (UnauthorizedAccessException)
                {
                    // Permission issue — skip this file
                }
            }
        }
    }

    // Explicit interface implementation — delegates to the static method
    // so existing callers can keep using GameFileExtractor.ReconstructVirtualAssetsAsync(...).
    Task IGameFileExtractor.ReconstructVirtualAssetsAsync(
        string assetsDir, string? assetIndexId, string version, CancellationToken ct)
        => ReconstructVirtualAssetsAsync(assetsDir, assetIndexId, version, ct);

    /// <summary>Try to parse a cached asset index JSON file and produce asset entry objects.
    /// Returns false when the file is missing, corrupt, or empty.</summary>
    private static bool TryParseAssetIndex(string indexPath, string objectsDir, out List<GameFileEntry> entries)
    {
        entries = [];

        if (!File.Exists(indexPath))
            return false;

        try
        {
            var json = File.ReadAllText(indexPath);
            var index = JsonSerializer.Deserialize<AssetIndexJson>(json, JsonOptions);
            if (index?.Objects == null || index.Objects.Count == 0)
                return false;

            foreach (var (key, value) in index.Objects)
            {
                var hash = value.Hash;
                if (string.IsNullOrEmpty(hash))
                    continue;

                var prefix = hash[..2];
                var assetPath = Path.Combine(objectsDir, prefix, hash);
                var assetUrl = $"{AssetDownloadBaseUrl}{prefix}/{hash}";

                entries.Add(new GameFileEntry
                {
                    Name = $"asset/{key}",
                    Path = assetPath,
                    Url = assetUrl,
                    Hash = hash,
                    Size = value.Size,
                });
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ── Asset index JSON models ──────────────────────────────

    internal sealed record AssetIndexJson
    {
        public bool Virtual { get; init; }
        public Dictionary<string, AssetObjectJson>? Objects { get; init; }
    }

    internal sealed record AssetObjectJson
    {
        public string? Hash { get; init; }
        public long Size { get; init; }
    }
}
