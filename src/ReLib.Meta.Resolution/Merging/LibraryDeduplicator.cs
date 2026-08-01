namespace ReLib.Meta.Resolution.Merging;

/// <summary>Deduplicates libraries by group:artifact coordinate, keeping the one from higher-order component.</summary>
internal static class LibraryDeduplicator
{
    /// <summary>
    /// Deduplicate libraries by group:artifact (first two parts of Maven coordinate).
    /// If two libraries share the same group:artifact, keep the one from the higher component Order.
    /// Different versions of the same artifact collapse — prefer the newer one.
    /// </summary>
    public static IReadOnlyList<LibraryEntry> DeduplicateByGroupArtifact(
        IReadOnlyList<(LibraryEntry library, int componentOrder)> libraries)
        => Deduplicate(libraries, versionAware: false);

    /// <summary>Deduplicate keying on the full coordinate <em>including</em> version, so multiple
    /// versions of the same artifact all survive. Required for installer tooling (e.g. Forge's
    /// processors pin exact srgutils 0.4.3 / 0.4.9 / 0.5.6) — collapsing to one version breaks the
    /// processor that demanded the dropped one. Only exact-duplicate coordinates collapse.</summary>
    public static IReadOnlyList<LibraryEntry> DeduplicateByFullCoordinate(
        IReadOnlyList<(LibraryEntry library, int componentOrder)> libraries)
        => Deduplicate(libraries, versionAware: true);

    private static IReadOnlyList<LibraryEntry> Deduplicate(
        IReadOnlyList<(LibraryEntry library, int componentOrder)> libraries, bool versionAware)
    {
        var best = new Dictionary<string, (LibraryEntry library, int componentOrder)>();

        foreach (var (lib, order) in libraries)
        {
            var key = versionAware ? GetGroupArtifactVersion(lib.Name) : GetGroupArtifact(lib.Name);
            if (key == null) continue;

            if (best.TryGetValue(key, out var existing))
            {
                if (Prefer(lib, order, existing.library, existing.componentOrder))
                    best[key] = (lib, order);
            }
            else
            {
                best[key] = (lib, order);
            }
        }

        return best.Values
            .OrderBy(v => v.componentOrder)
            .Select(v => v.library)
            .ToList()
            .AsReadOnly();
    }

    /// <summary>Decide whether <paramref name="candidate"/> should replace the current winner.
    /// Higher component order wins (a loader overrides the game). On an order tie — which happens
    /// when one component lists the same artifact at multiple versions (e.g. Forge shipping asm
    /// 9.2 and 9.7) — prefer the higher semantic version so the newer jar lands on the path.</summary>
    private static bool Prefer(
        LibraryEntry candidate, int candidateOrder, LibraryEntry current, int currentOrder)
    {
        if (candidateOrder != currentOrder)
            return candidateOrder > currentOrder;

        return CompareVersions(GetVersion(candidate.Name), GetVersion(current.Name)) > 0;
    }

    private static string? GetVersion(string name)
    {
        // Find the 3rd colon-delimited segment: group:artifact:version[:classifier]
        // using span-slicing to avoid a Split(':') array allocation on every tie-break.
        var span = name.AsSpan();
        var first = span.IndexOf(':');
        if (first < 0) return null;
        var second = span[(first + 1)..].IndexOf(':');
        if (second < 0) return null;
        return span[(first + second + 2)..].ToString();
    }

    /// <summary>Loose Maven-version comparison: split on '.'/'-', compare numeric segments
    /// numerically and everything else ordinally. Adequate for tie-breaking duplicate artifacts;
    /// not a full Maven version-range implementation.</summary>
    private static int CompareVersions(string? a, string? b)
    {
        if (a == b) return 0;
        if (a == null) return -1;
        if (b == null) return 1;

        var aParts = a.Split('.', '-');
        var bParts = b.Split('.', '-');
        var len = Math.Max(aParts.Length, bParts.Length);

        for (var i = 0; i < len; i++)
        {
            var aSeg = i < aParts.Length ? aParts[i] : "";
            var bSeg = i < bParts.Length ? bParts[i] : "";
            if (aSeg == bSeg) continue;

            var aNum = int.TryParse(aSeg, out var an);
            var bNum = int.TryParse(bSeg, out var bn);
            int cmp;
            if (aNum && bNum) cmp = an.CompareTo(bn);
            else cmp = string.CompareOrdinal(aSeg, bSeg);
            if (cmp != 0) return cmp;
        }

        return 0;
    }

    /// <summary>Full-coordinate key: group:artifact:version[:classifier]. Only truly identical
    /// coordinates collapse; different versions of the same artifact are kept distinct.</summary>
    private static string? GetGroupArtifactVersion(string name)
    {
        return name.AsSpan().Count(':') >= 2 ? name : null;
    }

    private static string? GetGroupArtifact(string name)
    {
        // Maven coordinate: group:artifact:version[:classifier]
        // Include classifier in dedup key so that artifacts with the same group:artifact
        // but different classifiers (e.g. forge:installer vs forge:universal) are treated as distinct.
        var parts = name.Split(':');
        if (parts.Length >= 4)
            return $"{parts[0]}:{parts[1]}:{parts[3]}";
        if (parts.Length >= 2)
            return $"{parts[0]}:{parts[1]}";
        return null;
    }
}
