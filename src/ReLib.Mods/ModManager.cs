using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ReLib.Mods.Metadata;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;

namespace ReLib.Mods;

/// <summary>Orchestrates mod installation, removal, and querying.
/// Uses a <c>.mods.json</c> manifest file inside the mods directory for metadata persistence.
/// Thread-safe for concurrent read/write access.</summary>
public sealed class ModManager : IModManager, IDisposable
{
    private const int ProgressReportIntervalBytes = 256 * 1024; // 256 KB
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly HttpClient _http;
    private readonly ReLibModsConfig _config;
    private readonly ILogger _logger;
    private readonly bool _ownsClient;
    private readonly SemaphoreSlim _manifestLock = new(1, 1);
    private readonly IReadOnlyList<IModProvider> _providers;
    // Manifests already probed for legacy jar-metadata enrichment this session, so later
    // List/Get queries don't re-open every stub jar under the lock (see EnrichManualMetadataAsync).
    private readonly HashSet<string> _enrichedManifests = new(StringComparer.Ordinal);

    /// <summary>Create a ModManager with injected providers (DI-style).</summary>
    public ModManager(
        IEnumerable<IModProvider> providers,
        HttpClient? http = null,
        ReLibModsConfig? config = null,
        ILogger<ModManager>? logger = null)
    {
        _providers = providers?.ToList().AsReadOnly() ?? [];
        _http = http ?? new HttpClient();
        _config = config ?? new ReLibModsConfig();
        _ownsClient = http == null;
        _logger = logger ?? NullLogger<ModManager>.Instance;
    }

    /// <summary>Create a ModManager with a pre-configured HttpClient (legacy constructor).</summary>
    public ModManager(HttpClient http, ReLibModsConfig? config = null, bool ownsClient = false, ILogger<ModManager>? logger = null)
    {
        _providers = [];
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _config = config ?? new ReLibModsConfig();
        _ownsClient = ownsClient;
        _logger = logger ?? NullLogger<ModManager>.Instance;
    }

    /// <inheritdoc/>
    public async Task<Mod> InstallModAsync(
        IModProvider provider,
        string projectId,
        string? fileId,
        string mcVersion,
        string? loader,
        string modsDir,
        IProgress<double>? progress = null,
        string? manifestPath = null,
        CancellationToken ct = default)
    {
        if (provider == null) throw new ArgumentNullException(nameof(provider));
        if (string.IsNullOrWhiteSpace(projectId))
            throw new ArgumentException("Project ID is required.", nameof(projectId));

        _logger.LogInformation("Installing mod {ProjectId} from {Source} into {ModsDir}",
            projectId, provider.Source, modsDir);

        Directory.CreateDirectory(modsDir);

        // Resolve mod version from provider
        Mod mod;
        if (fileId != null)
        {
            mod = await provider.GetFileAsync(projectId, fileId, ct).ConfigureAwait(false)
                  ?? throw new ModNotFoundException(projectId,
                      $"File '{fileId}' not found for project '{projectId}' on {provider.Source}.");
        }
        else
        {
            mod = await provider.GetLatestVersionAsync(projectId, mcVersion, loader, ct).ConfigureAwait(false)
                  ?? throw new ModNotFoundException(projectId,
                      $"No version of '{projectId}' found for MC {mcVersion} / {loader ?? "any loader"} on {provider.Source}.");
        }

        // Provider-supplied file names are untrusted — strip any path components so the
        // download and manifest entry stay inside the mods directory. Stamps the
        // resolution context so update checks can re-filter by the same version/loader.
        mod = mod with
        {
            FileName = Path.GetFileName(mod.FileName),
            McVersion = string.IsNullOrWhiteSpace(mcVersion) ? null : mcVersion,
            Loader = string.IsNullOrWhiteSpace(loader) ? null : loader,
        };

        // Download with progress reporting (atomic: write to .tmp, move into place on
        // success so a failed download never leaves a half-written file behind).
        var targetPath = Path.Combine(modsDir, mod.FileName);
        var tmpPath = targetPath + ".tmp";
        try
        {
            await DownloadWithProgressAsync(provider, mod, tmpPath, progress, ct).ConfigureAwait(false);
            File.Move(tmpPath, targetPath, overwrite: true);
            // A stale .disabled twin for the same file is now obsolete (the freshly
            // downloaded copy is the enabled one); without this it lingers forever and
            // can be moved back over the new jar by a later disable/enable cycle.
            var disabledTwin = targetPath + ".disabled";
            if (File.Exists(disabledTwin))
                File.Delete(disabledTwin);
        }
        catch
        {
            try { File.Delete(tmpPath); } catch { /* best effort */ }
            throw;
        }

        _logger.LogInformation("Downloaded {FileName} ({Size} bytes) from {Source}",
            mod.FileName, new FileInfo(targetPath).Length, provider.Source);

        // Register in manifest (thread-safe)
        await _manifestLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var path = ManifestPath(modsDir, manifestPath);
            var manifest = await LoadManifestInternalAsync(modsDir, path, ct).ConfigureAwait(false);
            manifest.RemoveAll(m =>
                m.Id.Equals(mod.Id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.FileName, mod.FileName, StringComparison.OrdinalIgnoreCase));
            manifest.Add(mod);
            await SaveManifestInternalAsync(path, manifest, ct).ConfigureAwait(false);
        }
        finally
        {
            _manifestLock.Release();
        }

        progress?.Report(100);
        return mod;
    }

    /// <inheritdoc/>
    public async Task<Mod> InstallModFromFileAsync(
        string filePath, string modsDir, string? manifestPath = null, ModSource? source = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Mod file not found.", filePath);

        var fileName = Path.GetFileName(filePath);
        var targetPath = Path.Combine(modsDir, fileName);

        Directory.CreateDirectory(modsDir);

        // Skip the copy when the source already lives in the target mods dir
        // (e.g. modpack import downloads straight into it) — copying a file onto
        // itself would fail with a sharing violation.
        var sameLocation = string.Equals(
            Path.GetFullPath(filePath),
            Path.GetFullPath(targetPath),
            StringComparison.Ordinal);

        // Copy and hash in a single streaming pass so large jars are not read from disk
        // twice (only a same-location source needs a separate hash pass over the target).
        string sha1, sha256;
        if (sameLocation)
        {
            (sha1, sha256) = await ComputeHashesAsync(targetPath, ct).ConfigureAwait(false);
        }
        else
        {
            using var sha1Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            using var sha256Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var tempPath = Path.Combine(
                modsDir, $".{fileName}.{Guid.NewGuid():N}.tmp");

            try
            {
                var input = File.OpenRead(filePath);
                await using (input.ConfigureAwait(false))
                {
                    var dest = new FileStream(
                        tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        bufferSize: 81920, useAsync: true);
                    await using (dest.ConfigureAwait(false))
                    {
                        var buffer = new byte[81920];
                        int read;
                        while ((read = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
                        {
                            sha1Hash.AppendData(buffer, 0, read);
                            sha256Hash.AppendData(buffer, 0, read);
                            await dest.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        }
                    }
                }

                ct.ThrowIfCancellationRequested();
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                try { File.Delete(tempPath); } catch { /* best effort */ }
                throw;
            }

            sha1 = Convert.ToHexStringLower(sha1Hash.GetHashAndReset());
            sha256 = Convert.ToHexStringLower(sha256Hash.GetHashAndReset());
        }

        // A stale .disabled twin left by an earlier disable/reinstall must not linger
        // next to the fresh enabled jar (it could be re-enabled over it later).
        var disabledTwin = targetPath + ".disabled";
        if (File.Exists(disabledTwin))
            File.Delete(disabledTwin);

        // Full metadata straight from the mod itself (name/version from the loader
        // metadata files); the file name is only a fallback, never the source of truth.
        var metadata = await JarMetadataReader.ReadAsync(targetPath, ct).ConfigureAwait(false);
        var modSource = source ?? ModSource.Manual;

        var mod = new Mod
        {
            Id = $"{modSource.ToString().ToLowerInvariant()}:{fileName}",
            Name = metadata?.Name ?? Path.GetFileNameWithoutExtension(fileName),
            FileName = fileName,
            Version = metadata?.Version,
            Source = modSource,
            Sha1 = sha1,
            Sha256 = sha256,
        };

        await _manifestLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var path = ManifestPath(modsDir, manifestPath);
            var manifest = await LoadManifestInternalAsync(modsDir, path, ct).ConfigureAwait(false);
            manifest.RemoveAll(m =>
                m.Id.Equals(mod.Id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(m.FileName, mod.FileName, StringComparison.OrdinalIgnoreCase));
            manifest.Add(mod);
            await SaveManifestInternalAsync(path, manifest, ct).ConfigureAwait(false);
        }
        finally
        {
            _manifestLock.Release();
        }

        return mod;
    }

    /// <inheritdoc/>
    public async Task<bool> RemoveModAsync(
        string modId, string modsDir, string? manifestPath = null, CancellationToken ct = default)
    {
        await _manifestLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var path = ManifestPath(modsDir, manifestPath);
            var manifest = await LoadManifestInternalAsync(modsDir, path, ct).ConfigureAwait(false);
            var index = FindModIndex(manifest, modId);
            if (index < 0) return false;
            var mod = manifest[index];

            var targetPath = Path.Combine(modsDir, Path.GetFileName(mod.FileName));
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
                _logger.LogInformation("Deleted mod file: {FileName}", mod.FileName);
            }
            // A disabled mod may exist on disk only as <name>.jar.disabled.
            var disabledTwin = targetPath + ".disabled";
            if (File.Exists(disabledTwin))
            {
                File.Delete(disabledTwin);
                _logger.LogInformation("Deleted disabled mod file: {FileName}", Path.GetFileName(disabledTwin));
            }

            manifest.RemoveAt(index);
            await SaveManifestInternalAsync(path, manifest, ct).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _manifestLock.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<bool> RemoveModByFileAsync(
        string fileName, string modsDir, string? manifestPath = null, CancellationToken ct = default)
    {
        await _manifestLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var path = ManifestPath(modsDir, manifestPath);
            var manifest = await LoadManifestInternalAsync(modsDir, path, ct).ConfigureAwait(false);
            var mod = manifest.FirstOrDefault(m =>
                string.Equals(m.FileName, fileName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.FileName, fileName + ".disabled", StringComparison.OrdinalIgnoreCase));

            if (mod != null)
                manifest.Remove(mod);

            var targetPath = Path.Combine(modsDir, Path.GetFileName(fileName));
            var deleted = false;
            if (File.Exists(targetPath))
            {
                File.Delete(targetPath);
                deleted = true;
                _logger.LogInformation("Deleted mod file: {FileName}", fileName);
            }
            else if (File.Exists(targetPath + ".disabled"))
            {
                // A disabled mod may live only as <name>.disabled on disk.
                File.Delete(targetPath + ".disabled");
                deleted = true;
                _logger.LogInformation("Deleted disabled mod file: {FileName}", fileName);
            }

            if (mod != null)
                await SaveManifestInternalAsync(path, manifest, ct).ConfigureAwait(false);

            return deleted || mod != null;
        }
        finally
        {
            _manifestLock.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Mod>> ListModsAsync(
        string modsDir, string? manifestPath = null, CancellationToken ct = default)
    {
        // Try manifest first
        await _manifestLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var path = ManifestPath(modsDir, manifestPath);
            var manifest = await LoadManifestInternalAsync(modsDir, path, ct).ConfigureAwait(false);
            if (manifest.Count > 0)
            {
                // Probe each manifest for jar-metadata enrichment once per session; jars
                // that cannot be improved (corrupt/non-mod) must not be re-opened on every
                // list/get while holding the manifest lock.
                if (_enrichedManifests.Add(path)
                    && await EnrichManualMetadataAsync(manifest, modsDir, ct).ConfigureAwait(false))
                {
                    await TrySaveManifestAsync(path, manifest, ct).ConfigureAwait(false);
                }
                return manifest.ToList().AsReadOnly();
            }
        }
        finally
        {
            _manifestLock.Release();
        }

        // Fallback: scan .jar files (no manifest yet)
        if (!Directory.Exists(modsDir))
            return [];

        var result = new List<Mod>();
        foreach (var file in Directory.GetFiles(modsDir, "*.jar"))
        {
            var fileName = Path.GetFileName(file);
            var metadata = await JarMetadataReader.ReadAsync(file, ct).ConfigureAwait(false);
            result.Add(new Mod
            {
                Id = $"manual:{fileName}",
                Name = metadata?.Name ?? Path.GetFileNameWithoutExtension(fileName),
                FileName = fileName,
                Source = ModSource.Manual,
                Version = metadata?.Version,
            });
        }
        return result.AsReadOnly();
    }

    /// <inheritdoc/>
    public async Task<Mod?> GetModAsync(
        string modId, string modsDir, string? manifestPath = null, CancellationToken ct = default)
    {
        await _manifestLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var path = ManifestPath(modsDir, manifestPath);
            var manifest = await LoadManifestInternalAsync(modsDir, path, ct).ConfigureAwait(false);
            if (_enrichedManifests.Add(path)
                && await EnrichManualMetadataAsync(manifest, modsDir, ct).ConfigureAwait(false))
            {
                await TrySaveManifestAsync(path, manifest, ct).ConfigureAwait(false);
            }
            var index = FindModIndex(manifest, modId);
            return index >= 0 ? manifest[index] : null;
        }
        finally
        {
            _manifestLock.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<bool> SetModEnabledAsync(
        string modId, bool enabled, string modsDir, string? manifestPath = null,
        CancellationToken ct = default)
    {
        await _manifestLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var path = ManifestPath(modsDir, manifestPath);
            var manifest = await LoadManifestInternalAsync(modsDir, path, ct).ConfigureAwait(false);
            var index = FindModIndex(manifest, modId);
            if (index < 0) return false;

            var mod = manifest[index];
            if (mod.IsEnabled == enabled)
                return true; // No-op: already in the requested state

            // The stored FileName only changes when the on-disk file is actually renamed;
            // otherwise it stays as the manifest currently holds it.
            var newFileName = mod.FileName;
            if (enabled)
            {
                // Re-enabling: strip any ".disabled" suffix and move the file back.
                var plain = Path.GetFileName(mod.FileName);
                if (plain.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    plain = plain[..^".disabled".Length];
                var target = Path.Combine(modsDir, plain);
                var disabledTwin = target + ".disabled";
                if (File.Exists(disabledTwin))
                {
                    // Never clobber a live plain jar with the stale .disabled blob (the
                    // user may have swapped in a newer build while it was disabled).
                    if (!File.Exists(target))
                        File.Move(disabledTwin, target, overwrite: true);
                    else
                        File.Delete(disabledTwin);
                }
                newFileName = plain;
            }
            else
            {
                // Disabling: the manifest still holds the plain name; append the suffix.
                var target = Path.Combine(modsDir, Path.GetFileName(mod.FileName));
                if (File.Exists(target))
                {
                    File.Move(target, target + ".disabled", overwrite: true);
                    newFileName = Path.GetFileName(target) + ".disabled";
                }
            }

            mod = mod with { IsEnabled = enabled, FileName = newFileName };
            manifest[index] = mod;
            await SaveManifestInternalAsync(path, manifest, ct).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _manifestLock.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<bool?> CheckForUpdateAsync(
        Mod mod, IModProvider provider, CancellationToken ct = default)
    {
        if (mod == null) throw new ArgumentNullException(nameof(mod));
        if (provider == null) throw new ArgumentNullException(nameof(provider));

        if (mod.Source == ModSource.Manual || !mod.CanHandle(provider))
            return null;

        return await provider.CheckForUpdateAsync(mod, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public IModProvider? GetProvider(ModSource source) =>
        _providers.FirstOrDefault(p => p.Source == source);

    /// <summary>Release resources if HttpClient is owned by this instance.</summary>
    public void Dispose()
    {
        if (_ownsClient)
            _http.Dispose();
        _manifestLock.Dispose();
    }

    // ── Private: Download with progress ──────────────────────

    private static async Task DownloadWithProgressAsync(
        IModProvider provider, Mod mod, string targetPath,
        IProgress<double>? progress, CancellationToken ct)
    {
        var stream = await provider.OpenDownloadStreamAsync(mod, ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var fileStream = File.Create(targetPath);
            await using (fileStream.ConfigureAwait(false))
            {
                long totalBytes = 0;
                long lastReportedBytes = 0;
                long? contentLength = null;

                // Try to get Content-Length from the stream if it's an HTTP response
                if (stream.CanSeek)
                {
                    contentLength = stream.Length;
                }

                var buffer = new byte[81920];
                int bytesRead;
                while ((bytesRead = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct).ConfigureAwait(false);
                    totalBytes += bytesRead;

                    // Report progress periodically
                    if (progress != null && totalBytes - lastReportedBytes >= ProgressReportIntervalBytes)
                    {
                        lastReportedBytes = totalBytes;
                        if (contentLength.HasValue && contentLength.Value > 0)
                        {
                            progress.Report((double)totalBytes / contentLength.Value * 100);
                        }
                    }
                }
            }
        }
    }

    // ── Manifest Management (thread-safe) ────────────────────

    private string ManifestPath(string modsDir, string? manifestPath) =>
        manifestPath ?? Path.Combine(modsDir, _config.ManifestFileName);

    /// <summary>Self-heals manifests written before jar metadata was read at install
    /// time: manual/mrpack mods whose Name is still the file-name stub get their real
    /// name/version read from the jar on disk. Best-effort — unreadable jars stay as-is.
    /// Returns true when the manifest changed and should be persisted.</summary>
    private static async Task<bool> EnrichManualMetadataAsync(
        List<Mod> manifest, string modsDir, CancellationToken ct)
    {
        var changed = false;
        for (var i = 0; i < manifest.Count; i++)
        {
            var mod = manifest[i];
            if (mod.Source is not (ModSource.Manual or ModSource.MrPack))
                continue;

            var stub = Path.GetFileNameWithoutExtension(mod.FileName);
            var isStub = string.IsNullOrEmpty(mod.Name)
                || mod.Name.Equals(stub, StringComparison.OrdinalIgnoreCase);
            if (!isStub)
                continue;

            var jarPath = Path.Combine(modsDir, Path.GetFileName(mod.FileName));
            if (!File.Exists(jarPath))
                continue;

            var meta = await JarMetadataReader.ReadAsync(jarPath, ct).ConfigureAwait(false);
            if (meta == null)
                continue;

            var name = string.IsNullOrEmpty(meta.Name) ? mod.Name : meta.Name;
            if (!Equals(name, mod.Name) || !Equals(meta.Version, mod.Version))
            {
                manifest[i] = mod with { Name = name, Version = meta.Version };
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>Resolve a mod by its id first, then by display name, then by file name
    /// (all case-insensitive). Lets callers address manual mods by their readable name
    /// instead of the opaque <c>manual:&lt;file&gt;.jar</c> id. Exact matches win; a single
    /// prefix match is accepted so partial handles (<c>language-reload</c>) work too.</summary>
    private static int FindModIndex(List<Mod> manifest, string idOrName)
    {
        // An empty/blank handle or an ambiguous prefix must never resolve to an
        // arbitrary manifest entry — Remove/Toggle operate on the returned entry, so a
        // guess could delete or disable the wrong mod.
        if (string.IsNullOrWhiteSpace(idOrName))
            return -1;

        for (var i = 0; i < manifest.Count; i++)
        {
            var m = manifest[i];
            if (m.Id.Equals(idOrName, StringComparison.OrdinalIgnoreCase)
                || (m.Name?.Equals(idOrName, StringComparison.OrdinalIgnoreCase) ?? false)
                || m.FileName.Equals(idOrName, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        // Partial/prefix match: accept only when exactly one candidate matches, so a
        // prefix shared by several entries resolves to "not found" rather than a guess.
        int? single = null;
        for (var i = 0; i < manifest.Count; i++)
        {
            var m = manifest[i];
            if (m.Id.StartsWith(idOrName, StringComparison.OrdinalIgnoreCase)
                || (m.Name?.StartsWith(idOrName, StringComparison.OrdinalIgnoreCase) ?? false)
                || m.FileName.StartsWith(idOrName, StringComparison.OrdinalIgnoreCase))
            {
                if (single != null)
                    return -1; // Ambiguous prefix — refuse rather than guess.
                single = i;
            }
        }
        return single ?? -1;
    }

    private static async Task<List<Mod>> LoadManifestInternalAsync(
        string modsDir, string manifestPath, CancellationToken ct)
    {
        // One-off migration: a legacy manifest inside the mods directory is moved to
        // the configured location, so callers with an external manifest (e.g. next to
        // the instance definition) keep their data across the move. Best-effort: if
        // the move fails the legacy file stays in place and the new manifest starts empty.
        if (!File.Exists(manifestPath))
        {
            var legacy = Path.Combine(modsDir, ".mods.json");
            if (File.Exists(legacy))
            {
                try
                {
                    var dir = Path.GetDirectoryName(manifestPath);
                    if (dir != null) Directory.CreateDirectory(dir);
                    File.Move(legacy, manifestPath);
                }
                catch
                {
                    // Best effort — leave the legacy file in place.
                }
            }
        }

        if (!File.Exists(manifestPath))
            return [];

        try
        {
            var stream = File.OpenRead(manifestPath);
            await using (stream.ConfigureAwait(false))
            {
                var result = await JsonSerializer.DeserializeAsync<List<Mod>>(stream, JsonOptions, ct)
                    .ConfigureAwait(false);
                return result ?? [];
            }
        }
        catch (JsonException)
        {
            // Corrupt manifest — keep a copy for recovery, then start fresh.
            try
            {
                File.Copy(manifestPath, manifestPath + ".corrupt", overwrite: true);
            }
            catch
            {
                // Best effort — the corrupt file stays where it is.
            }
            return [];
        }
    }

    private static async Task SaveManifestInternalAsync(
        string manifestPath, List<Mod> manifest, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(manifestPath);
        if (dir != null) Directory.CreateDirectory(dir);

        // Atomic write: tmp + move
        var tmpPath = manifestPath + ".tmp";
        var stream = File.Create(tmpPath);
        await using (stream.ConfigureAwait(false))
        {
            await JsonSerializer.SerializeAsync(stream, manifest, JsonOptions, ct)
                .ConfigureAwait(false);
        }
        File.Move(tmpPath, manifestPath, overwrite: true);
    }

    /// <summary>Best-effort manifest persistence for read/query paths. A failure to write
    /// (read-only mount, transient IO) must not turn a list/get into a fault — the caller
    /// still returns the in-memory result. Write operations (install/remove/enable) use
    /// <see cref="SaveManifestInternalAsync"/> directly so failures surface.</summary>
    private async Task TrySaveManifestAsync(string manifestPath, List<Mod> manifest, CancellationToken ct)
    {
        try
        {
            await SaveManifestInternalAsync(manifestPath, manifest, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogDebug(ex,
                "Failed to persist enriched manifest at {Path}; query proceeds with in-memory result.",
                manifestPath);
        }
    }

    // ── Hash utilities (truly async, single pass) ───────────

    /// <summary>Compute SHA-1 and SHA-256 of a file in one streaming pass, lowercase hex.</summary>
    private static async Task<(string Sha1, string Sha256)> ComputeHashesAsync(string path, CancellationToken ct)
    {
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                sha1.AppendData(buffer, 0, read);
                sha256.AppendData(buffer, 0, read);
            }
        }

        return (Convert.ToHexStringLower(sha1.GetHashAndReset()),
                Convert.ToHexStringLower(sha256.GetHashAndReset()));
    }
}
