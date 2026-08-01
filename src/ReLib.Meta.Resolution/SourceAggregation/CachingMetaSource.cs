using System.Text.Json;
using ReLib.Meta.Abstractions.Sourcing;

namespace ReLib.Meta.Resolution.SourceAggregation;

/// <summary>IMetaSource decorator that caches GetComponentAsync JSON responses to disk.</summary>
public sealed class CachingMetaSource : IMetaSource
{
    private readonly IMetaSource _inner;
    private readonly string _cacheDir;

    /// <param name="inner">Source to decorate.</param>
    /// <param name="cacheDir">Root directory for the on-disk JSON cache.</param>
    public CachingMetaSource(IMetaSource inner, string cacheDir)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _cacheDir = cacheDir ?? throw new ArgumentNullException(nameof(cacheDir));
    }

    /// <summary>Index is lightweight and source-specific — delegated without caching.</summary>
    public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        // Index is lightweight and source-specific — don't cache, just delegate.
        return await _inner.GetIndexAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Fetch a component, serving from the on-disk cache when available.</summary>
    public async Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
    {
        var cacheFile = Path.Combine(_cacheDir, uid, $"{version}.json");
        var dir = Path.GetDirectoryName(cacheFile)!;

        // Try cache hit
        if (File.Exists(cacheFile))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<MetaComponent>(
                    await File.ReadAllTextAsync(cacheFile, ct).ConfigureAwait(false));
                if (cached != null) return cached;
            }
            catch (JsonException) { /* stale/invalid — re-fetch */ }
        }

        // Fetch from source
        var component = await _inner.GetComponentAsync(uid, version, ct).ConfigureAwait(false);
        if (component != null)
        {
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(component);
            await File.WriteAllTextAsync(cacheFile, json, ct).ConfigureAwait(false);
        }

        return component;
    }
}
