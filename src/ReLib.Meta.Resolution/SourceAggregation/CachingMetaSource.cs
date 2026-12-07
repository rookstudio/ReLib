using System.Text.Json;
using ReLib.Meta.Abstractions.Sourcing;

namespace ReLib.Meta.Resolution.SourceAggregation;

/// <summary>
/// <see cref="IMetaSource"/> decorator that caches responses on disk.
///
/// <para><b>Freshness.</b> Each cache file's last-write time is its freshness stamp. A file
/// younger than the configured lifetime is served without touching the source; an older one is
/// revalidated by re-fetching. Component metadata at a pinned version is effectively immutable,
/// so its default lifetime is long (30 days) — long enough that repeated launches never hit the
/// network, short enough that a meta-repository correction is eventually picked up. The index is
/// mutable (new versions appear in it) and defaults to one hour.</para>
///
/// <para><b>Stale beats nothing.</b> When the source is unreachable, or has stopped serving a
/// component it once published, a stale cached copy is returned instead of failing. Without this
/// an already-installed instance could not be launched offline: <c>ResolveAsync</c> calls
/// <see cref="GetIndexAsync"/> on every resolve, so one failed request would be fatal.</para>
///
/// <para><b>Confinement.</b> Cache paths are built from uids and versions that came from remote
/// metadata, so both are checked against a conservative identifier alphabet before they are used
/// as path segments. See <c>IsSafeSegment</c>.</para>
///
/// <para><b>Atomicity.</b> Writes go to a process-private temporary file and are then moved into
/// place, so an interrupted write can never leave a half-written entry to be served later.
/// Cache I/O failures are swallowed by design: an unusable cache makes the launcher slower,
/// never broken.</para>
/// </summary>
internal sealed class CachingMetaSource : IMetaSource
{
    /// <summary>Default component lifetime. Metadata for a pinned version barely ever changes.</summary>
    internal static readonly TimeSpan DefaultComponentLifetime = TimeSpan.FromDays(30);

    /// <summary>Default index lifetime. New versions appear in the index, so revalidate hourly.</summary>
    internal static readonly TimeSpan DefaultIndexLifetime = TimeSpan.FromHours(1);

    /// <summary>Generation of the cached representation. The cache keys entries only by uid and
    /// version, so an entry a newer build would resolve differently — a changed <see
    /// cref="MetaComponent"/> shape, or a resolution step that now fills a field the old build left
    /// null, such as reading a library's <c>.sha1</c> sidecar — stays "fresh" for its whole lifetime
    /// and shadows the corrected metadata. Entries live under a per-generation segment so a bump
    /// leaves the old generation orphaned and unread rather than served stale. Bump it whenever the
    /// cached component content can change for the same uid+version.</summary>
    private const int CacheSchema = 7;

    private const string IndexFileName = "index.json";

    private readonly IMetaSource _inner;
    private readonly string _cacheDir;
    private readonly TimeSpan _componentLifetime;
    private readonly TimeSpan _indexLifetime;

    /// <param name="inner">Source to decorate.</param>
    /// <param name="cacheDir">Root directory for the on-disk JSON cache.</param>
    /// <param name="componentLifetime">How long a cached component is served without revalidating.
    /// <see cref="TimeSpan.Zero"/> revalidates every call; <see cref="TimeSpan.MaxValue"/> never
    /// revalidates. Null uses <see cref="DefaultComponentLifetime"/>.</param>
    /// <param name="indexLifetime">Same, for the source index. Null uses
    /// <see cref="DefaultIndexLifetime"/>.</param>
    public CachingMetaSource(
        IMetaSource inner,
        string cacheDir,
        TimeSpan? componentLifetime = null,
        TimeSpan? indexLifetime = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _cacheDir = cacheDir ?? throw new ArgumentNullException(nameof(cacheDir));
        _componentLifetime = componentLifetime ?? DefaultComponentLifetime;
        _indexLifetime = indexLifetime ?? DefaultIndexLifetime;
    }

    /// <summary>Fetch the source index, serving a cached copy while it is fresh and falling back
    /// to a stale copy when the source cannot be reached.</summary>
    public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        var cacheFile = Path.Combine(SchemaDir, IndexFileName);
        var cached = await ReadCacheAsync<List<MetaComponentRef>>(cacheFile, ct).ConfigureAwait(false);

        if (cached != null && IsFresh(cacheFile, _indexLifetime))
            return cached.AsReadOnly();

        try
        {
            var index = await _inner.GetIndexAsync(ct).ConfigureAwait(false);
            await WriteCacheAsync(cacheFile, index, ct).ConfigureAwait(false);
            return index;
        }
        catch (Exception ex) when (cached != null && IsSourceUnavailable(ex))
        {
            // The index is on the critical path of every resolve. Serving yesterday's copy is
            // what lets an installed instance launch with no network at all.
            return cached.AsReadOnly();
        }
    }

    /// <summary>Fetch a component, serving a cached copy while it is fresh and falling back to a
    /// stale copy when the source cannot be reached or no longer publishes it.</summary>
    public async Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
    {
        if (!TryGetCachePath(uid, version, out var cacheFile))
        {
            // Not cacheable — the identifiers cannot be turned into a confined path. Costs a
            // round-trip per call and nothing else.
            return await _inner.GetComponentAsync(uid, version, ct).ConfigureAwait(false);
        }

        var cached = await ReadCacheAsync<MetaComponent>(cacheFile, ct).ConfigureAwait(false);

        if (cached != null && IsFresh(cacheFile, _componentLifetime))
            return cached;

        try
        {
            var component = await _inner.GetComponentAsync(uid, version, ct).ConfigureAwait(false);
            if (component != null)
            {
                await WriteCacheAsync(cacheFile, component, ct).ConfigureAwait(false);
                return component;
            }

            // The source no longer has a component it published before — a pruned index, a
            // rotated mirror. The version is already installed locally; keep it launchable.
            return cached;
        }
        catch (Exception ex) when (cached != null && IsSourceUnavailable(ex))
        {
            return cached;
        }
    }

    // "The source could not answer", as opposed to a bug in the source implementation, which must
    // keep propagating. MetaSourceException is the documented contract; HttpRequestException is
    // caught too because CachingMetaSource wraps a caller-supplied IMetaSource that may not have
    // translated it, and burying an offline launch under a raw HTTP error helps nobody.
    private static bool IsSourceUnavailable(Exception ex) =>
        ex is MetaSourceException or HttpRequestException;

    // A file stamped in the future (clock skew, a restored backup) is treated as stale rather
    // than as fresh for however long the skew lasts.
    private static bool IsFresh(string path, TimeSpan lifetime)
    {
        if (lifetime <= TimeSpan.Zero) return false;
        if (lifetime == TimeSpan.MaxValue) return true;

        try
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(path);
            return age >= TimeSpan.Zero && age < lifetime;
        }
        catch (Exception ex) when (IsCacheIoFailure(ex))
        {
            return false;
        }
    }

    // Cache path segments come from remote metadata: a component's `requires` list carries uids
    // the source chose and the index carries versions. A segment containing a directory
    // separator, a drive specifier or a `..` traversal would let that remote data steer a file
    // write outside the cache directory, so only a conservative identifier alphabet is accepted.
    // Real uids ("net.minecraft", "org.lwjgl3") and versions ("1.20.1-47.3.0", "1.20.1_HD_U_I6",
    // "23w45a") all fit; anything else is simply not cached.
    private static bool IsSafeSegment(string? segment) =>
        segment is { Length: > 0 and <= 128 }
        && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+')
        && segment.Any(c => c != '.');

    private bool TryGetCachePath(string uid, string version, out string path)
    {
        if (!IsSafeSegment(uid) || !IsSafeSegment(version))
        {
            path = string.Empty;
            return false;
        }

        path = Path.Combine(SchemaDir, uid, version + ".json");
        return true;
    }

    /// <summary>Root of the current cache generation. Confined to <see cref="_cacheDir"/>: the
    /// segment is a compile-time constant, never remote data.</summary>
    private string SchemaDir => Path.Combine(_cacheDir, "s" + CacheSchema);

    private static async Task<T?> ReadCacheAsync<T>(string path, CancellationToken ct)
        where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;
            var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<T>(json);
        }
        catch (Exception ex) when (IsCacheIoFailure(ex))
        {
            // Corrupt, truncated, locked by another launcher process, or written by an older
            // schema — all mean the same thing here: no usable cache entry.
            return null;
        }
    }

    private static async Task WriteCacheAsync<T>(string path, T value, CancellationToken ct)
    {
        // Process-private temp name: two launchers sharing one cache directory must not write to
        // the same scratch file. The move is atomic, so a reader sees either the old entry or the
        // new one, never a partial write.
        var temp = $"{path}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(value), ct).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (IsCacheIoFailure(ex))
        {
            TryDelete(temp);
        }
        catch (OperationCanceledException)
        {
            TryDelete(temp);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (IsCacheIoFailure(ex)) { /* nothing to do about it */ }
    }

    // Everything a disk cache can plausibly fail with. Deliberately does not include
    // OperationCanceledException, which must always propagate.
    private static bool IsCacheIoFailure(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException
           or JsonException or ArgumentException;
}
