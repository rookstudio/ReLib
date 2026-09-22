namespace ReLib.Meta.Resolution.SourceAggregation;

/// <summary>
/// Aggregates multiple IMetaSource instances.
/// Query order: first registered → first checked. Returns first non-null result.
/// Index: merged list, deduplicated by (uid, version).
///
/// Resilience: a failing source (throws <see cref="MetaSourceException"/>) is skipped
/// and the query continues with the next source. The failure is only surfaced when
/// <em>every</em> source fails — so one flaky provider can never take down the whole
/// resolution. <see cref="OperationCanceledException"/> always propagates.
/// </summary>
internal sealed class CompositeMetaSource : IMetaSource
{
    private readonly IReadOnlyList<IMetaSource> _sources;

    /// <param name="sources">Sources to aggregate, in query priority order.</param>
    public CompositeMetaSource(IEnumerable<IMetaSource> sources)
    {
        _sources = sources?.ToList().AsReadOnly()
                   ?? throw new ArgumentNullException(nameof(sources));
    }

    /// <summary>Gets merged index from all sources, deduplicated by (uid, version).
    /// Sources that fail are skipped; the last failure is rethrown only if no source succeeds.</summary>
    public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        var seen = new HashSet<(string uid, string version)>();
        var result = new List<MetaComponentRef>();
        MetaSourceException? lastError = null;

        foreach (var source in _sources)
        {
            try
            {
                var index = await source.GetIndexAsync(ct).ConfigureAwait(false);
                foreach (var item in index)
                {
                    var key = (item.Uid, item.Version);
                    if (seen.Add(key))
                        result.Add(item);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (MetaSourceException ex)
            {
                // Skip this source; try the next one.
                lastError = ex;
            }
        }

        if (result.Count == 0 && lastError != null)
            throw lastError;

        return result.AsReadOnly();
    }

    /// <summary>Gets a component from the first source that has it.
    /// Sources that fail are skipped; the last failure is rethrown only if no source succeeds.</summary>
    public async Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
    {
        MetaSourceException? lastError = null;

        foreach (var source in _sources)
        {
            try
            {
                var component = await source.GetComponentAsync(uid, version, ct).ConfigureAwait(false);
                if (component != null)
                    return component;
            }
            catch (OperationCanceledException) { throw; }
            catch (MetaSourceException ex)
            {
                // Skip this source; try the next one.
                lastError = ex;
            }
        }

        if (lastError != null)
            throw lastError;

        return null;
    }
}
