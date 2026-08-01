namespace ReLib.Meta.Resolution.Graph.Internal;

/// <summary>Matches MetaRequirement against available components in the index.</summary>
internal static class RequirementMatcher
{
    /// <summary>
    /// Match a requirement against the source index.
    /// Returns a MetaComponentRef to fetch, or null if the requirement cannot be satisfied.
    /// </summary>
    public static MetaComponentRef? Match(
        MetaRequirement requirement,
        IReadOnlyList<MetaComponentRef> index,
        IReadOnlyList<MetaComponent> alreadyResolved,
        SuggestStrategy suggestStrategy)
    {
        // 1. equals + uid → exact match. If not in index, construct ref directly.
        if (requirement.ExactVersion != null)
        {
            var ref_ = index.FirstOrDefault(r =>
                r.Uid == requirement.Uid && r.Version == requirement.ExactVersion);
            if (ref_ != null) return ref_;

            var resolved = alreadyResolved.FirstOrDefault(c =>
                c.Uid == requirement.Uid && c.Version == requirement.ExactVersion);
            if (resolved != null)
                return new MetaComponentRef { Uid = resolved.Uid, Version = resolved.Version };

            // Exact uid+version known — try direct fetch
            return new MetaComponentRef { Uid = requirement.Uid, Version = requirement.ExactVersion };
        }

        // 2. suggests + uid
        if (requirement.Suggests != null)
        {
            // Try exact match in index
            var exact = index.FirstOrDefault(r =>
                r.Uid == requirement.Uid && r.Version == requirement.Suggests);
            if (exact != null) return exact;

            // Already resolved?
            var resolved = alreadyResolved.FirstOrDefault(c =>
                c.Uid == requirement.Uid && c.Version == requirement.Suggests);
            if (resolved != null)
                return new MetaComponentRef { Uid = resolved.Uid, Version = resolved.Version };

            // Strategy-based fallback
            if (suggestStrategy == SuggestStrategy.Ignore) return null;

            var uidRefs = index.Where(r => r.Uid == requirement.Uid).ToList();
            if (uidRefs.Count == 0) return null;

            if (suggestStrategy == SuggestStrategy.UseRecommended)
                return uidRefs.FirstOrDefault(r => r.Recommended) ?? uidRefs.First();

            if (suggestStrategy == SuggestStrategy.UseLatest)
                return uidRefs.OrderByDescending(r => r.Version, StringComparer.Ordinal).First();
        }

        // 3. uid only → any version
        if (requirement.Uid != null)
        {
            var first = index.FirstOrDefault(r => r.Uid == requirement.Uid);
            if (first != null) return first;

            var resolved = alreadyResolved.FirstOrDefault(c => c.Uid == requirement.Uid);
            if (resolved != null)
                return new MetaComponentRef { Uid = resolved.Uid, Version = resolved.Version };

            return null;
        }

        return null;
    }
}
