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

        // Ensure the asset index JSON is on disk before parsing the object list from it.
        // The index must be parsed to enumerate the individual asset objects, so it is
        // downloaded here (it is small, ~hundreds of KB) rather than queued through the
        // installer pipeline.
        var indexPath = Path.Combine(indexesDir, $"{assetIndex.Id}.json");
        if (!await IsIndexCurrentAsync(indexPath, assetIndex.Sha1, ct).ConfigureAwait(false))
            await DownloadIndexAsync(indexPath, assetIndex.Url, assetIndex.Sha1, http, ct).ConfigureAwait(false);

        var entries = new List<GameFileEntry>();

        // Parse the (now present) index into per-object download entries (once).
        if (TryParseAssetIndex(indexPath, objectsDir, out var objects))
            entries.AddRange(objects);

        // Virtual assets for legacy (pre-1.6) versions reuse the same parsed object list —
        // re-parsing the index (identical args ⇒ identical list) and appending it again
        // would duplicate every entry. Only create the virtual output folder here.
        if (assetIndex.Id is "legacy" or "pre-1.6")
        {
            var virtualDir = Path.Combine(assetsDir, "virtual", "legacy");
            Directory.CreateDirectory(virtualDir);
        }

        return entries;
    }

    /// <summary>True when the asset index file exists on disk and, when a SHA-1 is known,
    /// its content matches it.</summary>
    private static async Task<bool> IsIndexCurrentAsync(string indexPath, string sha1, CancellationToken ct)
    {
        if (!File.Exists(indexPath))
            return false;

        if (string.IsNullOrEmpty(sha1))
            return false; // No hash to verify against — re-download rather than trust a stale file.

        await using var stream = File.OpenRead(indexPath);
        var hash = await System.Security.Cryptography.SHA1.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash) == sha1.ToLowerInvariant();
    }

    /// <summary>Download the asset index JSON to <paramref name="indexPath"/>, verifying the
    /// SHA-1 when one is provided. A failed or mismatched download throws.</summary>
    private static async Task DownloadIndexAsync(
        string indexPath, string url, string sha1, HttpClient http, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(indexPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // The index previously flowed through the retrying parallel installer pipeline;
        // fetched here once, add bounded retries so a single transient blip (DNS, reset,
        // 5xx, timeout) does not abort the entire install.
        const int maxAttempts = 3;
        Exception? last = null;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            var tempPath = indexPath + ".tmp";
            try
            {
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                await using (var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var file = File.Create(tempPath))
                    await stream.CopyToAsync(file, ct).ConfigureAwait(false);

                if (!string.IsNullOrEmpty(sha1))
                {
                    await using var verify = File.OpenRead(tempPath);
                    var hash = await System.Security.Cryptography.SHA1.HashDataAsync(verify, ct).ConfigureAwait(false);
                    if (Convert.ToHexStringLower(hash) != sha1.ToLowerInvariant())
                        throw new InvalidDataException($"SHA-1 mismatch for asset index {url}");
                }

                File.Move(tempPath, indexPath, overwrite: true);
                return;
            }
            catch (InvalidDataException)
            {
                // Deterministic content mismatch — retrying cannot fix it.
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
                throw;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Network timeout, not caller cancellation — retry.
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
                last = new IOException($"Timed out downloading asset index {url}");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
                last = ex;
            }
        }

        throw last ?? new IOException($"Failed to download asset index {url}");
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
