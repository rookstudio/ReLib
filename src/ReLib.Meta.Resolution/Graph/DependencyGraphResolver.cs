namespace ReLib.Meta.Resolution.Graph;

using Internal;

/// <summary>
/// Resolves a dependency graph from a set of root components.
/// Uses requires/recommends/suggests from each component to build a complete graph.
/// </summary>
internal sealed class DependencyGraphResolver
{
    private readonly IMetaSource _source;
    private readonly DependencyGraphResolverOptions _options;

    /// <param name="source">Source for component metadata lookups.</param>
    /// <param name="options">Resolution options (recommends inclusion, conflict handling).</param>
    public DependencyGraphResolver(IMetaSource source, DependencyGraphResolverOptions? options = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _options = options ?? new DependencyGraphResolverOptions();
    }

    /// <summary>
    /// Resolve a root set of components and their dependencies.
    /// Throws ResolutionConflictException on equals-conflict.
    /// </summary>
    public async Task<DependencyGraphResult> ResolveAsync(
        IReadOnlyList<MetaComponentRef> roots,
        CancellationToken ct = default)
    {
        if (roots == null || roots.Count == 0)
            return new DependencyGraphResult { Components = [] };

        var index = await _source.GetIndexAsync(ct).ConfigureAwait(false);
        var resolved = new List<MetaComponent>();
        var visited = new HashSet<(string uid, string version)>();

        // Load all root components first to check for conflicts.
        // A root the source cannot provide is a hard error, never a silent skip — silently
        // dropping it would produce a "vanilla-only" profile for a requested loader.
        var rootComponents = new List<MetaComponent>();
        foreach (var root in roots)
        {
            var component = await _source.GetComponentAsync(root.Uid, root.Version, ct).ConfigureAwait(false);
            if (component == null)
                throw new ComponentNotFoundException(root.Uid, root.Version);
            rootComponents.Add(component);
        }

        // Check for equals conflicts across all root components
        CheckForEqualsConflicts(rootComponents);

        // Requirements are matched against roots from every branch, not only already-dequeued
        // ones. Root order is the caller's business; a loader listed first must still see the
        // game root's version when resolving a version-less helper such as Fabric intermediary.
        var knownComponents = new List<MetaComponent>(rootComponents);

        var pending = new Queue<MetaComponent>();
        foreach (var component in rootComponents)
        {
            pending.Enqueue(component);
        }

        // Accumulate all resolved Requires to re-check for equals conflicts after each BFS step.
        // CheckForEqualsConflicts on the root set alone misses conflicts introduced by
        // non-root components' exact-version requirements resolved during traversal.
        var allRequires = new List<(MetaRequirement req, MetaComponent source)>();
        foreach (var root in rootComponents)
        {
            if (root.Requires != null)
            {
                foreach (var req in root.Requires)
                    allRequires.Add((req, root));
            }
        }

        // Resolve breadth-first
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            var component = pending.Dequeue();
            var key = (component.Uid, component.Version);

            if (!visited.Add(key)) continue;

            resolved.Add(component);

            // Process requires (hard dependencies)
            if (component.Requires != null)
            {
                foreach (var req in component.Requires)
                {
                    // Check for equals conflicts against all previously collected requires
                    if (req.ExactVersion != null)
                    {
                        foreach (var (existingReq, existingSource) in allRequires)
                        {
                            if (existingReq.Uid == req.Uid
                                && existingReq.ExactVersion != null
                                && existingReq.ExactVersion != req.ExactVersion)
                            {
                                throw new ResolutionConflictException(
                                    req.Uid, existingReq.ExactVersion, req.ExactVersion);
                            }
                        }
                        allRequires.Add((req, component));
                    }

                    var match = RequirementMatcher.Match(req, index, knownComponents, _options.SuggestStrategy);
                    if (match != null && !visited.Contains((match.Uid, match.Version)))
                    {
                        var nextComponent = await _source.GetComponentAsync(match.Uid, match.Version, ct).ConfigureAwait(false);
                        if (nextComponent != null)
                        {
                            knownComponents.Add(nextComponent);
                            pending.Enqueue(nextComponent);
                        }
                    }
                }
            }

            // Process recommends (soft dependencies)
            if (_options.RecommendStrategy == RecommendStrategy.UseBestEffort && component.Recommends != null)
            {
                foreach (var rec in component.Recommends)
                {
                    var match = RequirementMatcher.Match(rec, index, knownComponents, _options.SuggestStrategy);
                    if (match != null && !visited.Contains((match.Uid, match.Version)))
                    {
                        var nextComponent = await _source.GetComponentAsync(match.Uid, match.Version, ct).ConfigureAwait(false);
                        if (nextComponent != null)
                        {
                            knownComponents.Add(nextComponent);
                            pending.Enqueue(nextComponent);
                        }
                    }
                }
            }

            // Process AutoResolve (source-suggested additional components, e.g. LWJGL for MC 1.17+)
            if (component.AutoResolve != null)
            {
                foreach (var autoRef in component.AutoResolve)
                {
                    if (!visited.Contains((autoRef.Uid, autoRef.Version)))
                    {
                        var nextComponent = await _source.GetComponentAsync(autoRef.Uid, autoRef.Version, ct).ConfigureAwait(false);
                        if (nextComponent != null)
                        {
                            knownComponents.Add(nextComponent);
                            pending.Enqueue(nextComponent);
                        }
                    }
                }
            }
        }

        // Sort by Order field ascending
        resolved.Sort((a, b) => a.Order.CompareTo(b.Order));

        return new DependencyGraphResult
        {
            Components = resolved.AsReadOnly(),
        };
    }

    /// <summary>
    /// Check for equals conflicts: two root components require the same uid
    /// with different exact versions.
    /// </summary>
    private static void CheckForEqualsConflicts(IReadOnlyList<MetaComponent> rootComponents)
    {
        var equalsMap = new Dictionary<string, (string version, MetaComponent component)>();
        var rootVersions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var root in rootComponents)
            rootVersions.TryAdd(root.Uid, root.Version);

        foreach (var component in rootComponents)
        {
            if (component.Requires == null) continue;

            foreach (var req in component.Requires)
            {
                if (req.ExactVersion == null) continue;

                // A requirement that pins a uid already present as a root must agree with that
                // root, not just with other requirements. Otherwise the BFS silently fetches a
                // second version of the same component and the merger receives both.
                if (rootVersions.TryGetValue(req.Uid, out var rootVersion)
                    && rootVersion != req.ExactVersion)
                {
                    throw new ResolutionConflictException(req.Uid, rootVersion, req.ExactVersion);
                }

                if (equalsMap.TryGetValue(req.Uid, out var existing))
                {
                    if (existing.version != req.ExactVersion)
                    {
                        throw new ResolutionConflictException(
                            req.Uid, existing.version, req.ExactVersion);
                    }
                }
                else
                {
                    equalsMap[req.Uid] = (req.ExactVersion, component);
                }
            }
        }
    }
}
