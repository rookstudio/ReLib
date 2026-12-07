using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Install;

namespace ReLib.Engine.Installer;

/// <summary>Persisted record of files whose on-disk digest already matched the published one, so a
/// later install can trust them without re-hashing every artifact. Entries are keyed by absolute
/// path and only count when the digest, algorithm, exact size, and last-write time all still
/// match; any other state falls back to the normal hash check.
///
/// <para>The cache is an optimization, never a source of trust on its own: it can only confirm a
/// digest the caller already has. A missing or malformed file is treated as an empty cache and a
/// write failure is logged and ignored — neither can fail an install.</para></summary>
internal sealed class VerifiedFileCache : IDisposable
{
    private const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly string _path;
    private readonly ILogger? _logger;
    private readonly ConcurrentDictionary<string, Entry> _entries;

    /// <param name="path">Cache file path; its parent directory is created on the first flush.</param>
    /// <param name="logger">Optional logger for cache read/write failures.</param>
    public VerifiedFileCache(string path, ILogger? logger = null)
    {
        _path = Path.GetFullPath(path);
        _logger = logger;
        _entries = Load(_path, logger);
    }

    /// <summary>Create the cache, or return <see langword="null"/> when the path cannot be
    /// normalized. A cache that cannot even be addressed must never fail the install that asked
    /// for it.</summary>
    public static VerifiedFileCache? TryCreate(string path, ILogger? logger)
    {
        try
        {
            return new VerifiedFileCache(path, logger);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            logger?.LogWarning(ex, "Disabling the verified-file cache at {CachePath}", path);
            return null;
        }
    }

    /// <summary>Whether an entry matches every trust factor. A digest is required, so an entry
    /// without one is never considered verified.</summary>
    public bool IsVerified(
        string path, string digest, FileHashAlgorithm algorithm, long size, DateTime lastWriteUtc)
    {
        if (string.IsNullOrEmpty(digest))
            return false;

        if (!_entries.TryGetValue(Path.GetFullPath(path), out var entry))
            return false;

        return entry.Size == size
            && entry.Algorithm == algorithm
            && entry.LastWriteUtcTicks == lastWriteUtc.Ticks
            && string.Equals(entry.Digest, digest, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Record a file as verified. No-ops without a digest: a size alone is not integrity.</summary>
    public void MarkVerified(
        string path, string digest, FileHashAlgorithm algorithm, long size, DateTime lastWriteUtc)
    {
        if (string.IsNullOrEmpty(digest))
            return;

        _entries[Path.GetFullPath(path)] = new Entry
        {
            Digest = digest,
            Algorithm = algorithm,
            Size = size,
            LastWriteUtcTicks = lastWriteUtc.Ticks,
        };
    }

    /// <summary>Write the cache atomically (temp file + move), creating its directory. Failures are
    /// best effort: a cache that cannot be persisted just means the next install re-hashes.</summary>
    public void Flush()
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var document = new CacheDocument
            {
                Version = CurrentVersion,
                Files = new Dictionary<string, Entry>(_entries, PathComparer),
            };

            var tempPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = File.Create(tempPath))
                    JsonSerializer.Serialize(stream, document, JsonOptions);
                File.Move(tempPath, _path, overwrite: true);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch (IOException) { /* best effort */ }
                catch (UnauthorizedAccessException) { /* best effort */ }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException or ArgumentException)
        {
            _logger?.LogWarning(ex, "Failed to write the verified-file cache at {CachePath}", _path);
        }
    }

    /// <inheritdoc />
    public void Dispose() => Flush();

    private static ConcurrentDictionary<string, Entry> Load(string path, ILogger? logger)
    {
        var entries = new ConcurrentDictionary<string, Entry>(PathComparer);
        try
        {
            if (!File.Exists(path))
                return entries;

            using var stream = File.OpenRead(path);
            var document = JsonSerializer.Deserialize<CacheDocument>(stream, JsonOptions);
            if (document?.Files is null)
                return entries;

            foreach (var (key, entry) in document.Files)
            {
                if (string.IsNullOrWhiteSpace(key) || entry is null || string.IsNullOrEmpty(entry.Digest))
                    continue;
                entries[key] = entry;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException or ArgumentException)
        {
            logger?.LogWarning(ex, "Ignoring the unreadable verified-file cache at {CachePath}", path);
            entries.Clear();
        }

        return entries;
    }

    private sealed class CacheDocument
    {
        // Explicit and public: System.Text.Json reflects over this private nested type, so the
        // parameterless constructor must be reachable without relying on the implicit one.
        public CacheDocument() { }

        public int Version { get; set; }

        public Dictionary<string, Entry> Files { get; set; } = new();
    }

    private sealed class Entry
    {
        // Same reason as CacheDocument: a private nested type needs a public parameterless
        // constructor for the serializer to instantiate it.
        public Entry() { }

        public string Digest { get; set; } = "";

        public FileHashAlgorithm Algorithm { get; set; }

        public long Size { get; set; }

        public long LastWriteUtcTicks { get; set; }
    }
}
