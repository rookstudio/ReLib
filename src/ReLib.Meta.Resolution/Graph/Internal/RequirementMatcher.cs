namespace ReLib.Meta.Resolution.Graph.Internal;

using ReLib.Meta.Abstractions;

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
            // An already-resolved component of this uid satisfies the requirement — never
            // resolve a second, conflicting version.
            var resolved = alreadyResolved.FirstOrDefault(c => c.Uid == requirement.Uid);
            if (resolved != null)
                return new MetaComponentRef { Uid = resolved.Uid, Version = resolved.Version };

            var candidates = index.Where(r => r.Uid == requirement.Uid).ToList();
            if (candidates.Count == 0)
                return null;

            // Version-less requirement: when a Minecraft version is already resolved, prefer
            // index entries built for it. Loader support components (e.g. Fabric's
            // intermediary) are indexed per Minecraft version, and blindly picking the newest
            // can pull one that requires a different Minecraft version and conflicts with the
            // pinned game version.
            var resolvedMc = alreadyResolved
                .FirstOrDefault(c => c.Uid == WellKnownUids.Minecraft)?.Version;
            if (resolvedMc != null)
            {
                var compatible = candidates
                    .Where(c => IsCompatibleWithMc(c, resolvedMc))
                    .ToList();
                if (compatible.Count > 0)
                    candidates = compatible;
            }

            var recommended = candidates.FirstOrDefault(c => c.Recommended);
            return recommended ?? candidates
                .OrderByDescending(c => c.Version, StringComparer.Ordinal)
                .First();
        }

        return null;
    }

    /// <summary>Whether an index entry's declared Minecraft constraint accepts
    /// <paramref name="mcVersion"/> (exact <c>McVersion</c>, bracketed
    /// <c>McVersionRange</c>, or unconstrained).</summary>
    private static bool IsCompatibleWithMc(MetaComponentRef candidate, string mcVersion)
    {
        if (candidate.McVersion != null)
            return candidate.McVersion == mcVersion;

        if (candidate.McVersionRange != null)
            return McRangeContains(candidate.McVersionRange, mcVersion);

        return true;
    }

    /// <summary>Minimal Maven-style range containment ([a,b], (a,b), [a,), (,b], exact) with
    /// numeric segment comparison, ordinal fallback for non-numeric segments (snapshots).</summary>
    internal static bool McRangeContains(string range, string version)
    {
        var trimmed = range.Trim();
        // A remote index entry can carry an empty or malformed constraint. Treat it as
        // unconstrained rather than indexing past the end of the string.
        if (trimmed.Length < 2)
            return false;

        var inclusiveMin = trimmed[0] != '(';
        var inclusiveMax = trimmed[^1] != ')';
        var inner = trimmed[1..^1];

        var comma = inner.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0)
            return CompareVersions(inner, version) == 0;

        var minPart = inner[..comma].Trim();
        var maxPart = inner[(comma + 1)..].Trim();

        if (minPart.Length > 0)
        {
            var cmp = CompareVersions(minPart, version);
            if (cmp > 0 || (cmp == 0 && !inclusiveMin))
                return false;
        }

        if (maxPart.Length > 0)
        {
            var cmp = CompareVersions(version, maxPart);
            if (cmp > 0 || (cmp == 0 && !inclusiveMax))
                return false;
        }

        return true;
    }

    /// <summary>Compare two dotted versions segment-wise, with numeric runs compared as numbers.
    /// That keeps <c>26.3-snapshot-10</c> newer than <c>26.3-snapshot-9</c> while still ordering
    /// legacy releases and loader versions by their dotted numbers.</summary>
    private static int CompareVersions(string a, string b)
    {
        var aParts = a.Split('.');
        var bParts = b.Split('.');

        for (var i = 0; i < Math.Max(aParts.Length, bParts.Length); i++)
        {
            var av = i < aParts.Length ? aParts[i] : "0";
            var bv = i < bParts.Length ? bParts[i] : "0";
            var comparison = ComparePart(av, bv);
            if (comparison != 0)
                return comparison;
        }

        return 0;
    }

    private static int ComparePart(string left, string right)
    {
        var i = 0;
        var j = 0;
        while (i < left.Length && j < right.Length)
        {
            if (char.IsAsciiDigit(left[i]) && char.IsAsciiDigit(right[j]))
            {
                var leftStart = i;
                var rightStart = j;
                while (i < left.Length && char.IsAsciiDigit(left[i]))
                    i++;
                while (j < right.Length && char.IsAsciiDigit(right[j]))
                    j++;
                var leftNumber = left[leftStart..i].TrimStart('0');
                var rightNumber = right[rightStart..j].TrimStart('0');
                var comparison = leftNumber.Length.CompareTo(rightNumber.Length);
                if (comparison != 0)
                    return comparison;
                comparison = string.CompareOrdinal(leftNumber, rightNumber);
                if (comparison != 0)
                    return comparison;
                continue;
            }

            if (left[i] != right[j])
                return left[i].CompareTo(right[j]);
            i++;
            j++;
        }

        return (left.Length - i).CompareTo(right.Length - j);
    }
}
