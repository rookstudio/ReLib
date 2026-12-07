namespace ReLib.Meta.Resolution.Merging;

using ReLib.Meta.Resolution.Merging.Internal;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Evaluation;

/// <summary>Merges multiple MetaComponent instances into a single LaunchProfile.</summary>
internal sealed class ProfileMerger
{
    /// <summary>
    /// Merge a list of components into a LaunchProfile (sorted internally by Order ascending).
    /// Rules:
    /// - MainClass: last non-null wins (highest order)
    /// - Libraries: deduplicated by group:artifact via LibraryDeduplicator, filtered by evaluation context
    /// - Arguments: merged via ArgumentMerger, then evaluated to flat strings by RulesEvaluator
    /// - Traits: unified set; TraitApplier transforms known traits
    /// - AssetIndex, JavaRequirement: from component with lowest Order
    /// </summary>
    // Instance method on purpose: the merger is a constructor dependency of ReLibClient, which
    // is what lets a caller substitute the merge step. Making it static because today's
    // implementation happens to be stateless would dissolve that seam.
#pragma warning disable CA1822 // Mark members as static
    public LaunchProfile Merge(IReadOnlyList<MetaComponent> components, EvaluationContext? ctx = null)
#pragma warning restore CA1822
    {
        if (components == null || components.Count == 0)
            throw new ArgumentException("At least one component is required", nameof(components));

        // Sort by Order ascending
        var sorted = components.OrderBy(c => c.Order).ToList();

        // MainClass: last non-null wins
        var mainClass = sorted
            .Select(c => c.Fragment?.MainClass)
            .LastOrDefault(mc => mc != null);

        // Tier: highest-order component that declares one wins (a loader overrides the game).
        // Default to Vanilla — a bare Minecraft install launches with a plain classpath.
        var tier = sorted
            .Select(c => c.Fragment?.Tier)
            .LastOrDefault(t => t != null) ?? LaunchTier.Vanilla;

        // Libraries — extracted via helper to avoid three copy-paste blocks.
        // When an EvaluationContext is provided, filter libraries by their rules.
        var rawLibraries = ExtractLibrariesRaw(sorted, static f => f?.Libraries ?? []);
        var rawModuleLibraries = ExtractLibrariesRaw(sorted, static f => f?.ModuleLibraries ?? []);
        var rawInstallerLibraries = ExtractLibrariesRaw(sorted, static f => f?.InstallerLibraries ?? []);

        // Filter (by rules) and deduplicate each library family via a shared helper.
        // A Name→componentOrder dictionary avoids the O(N*M) `.First()` re-lookup pattern.
        var libraries = FilterDeduplicateLibraries(rawLibraries, ctx, dedupByGroupArtifact: true);
        var moduleLibraries = FilterDeduplicateLibraries(rawModuleLibraries, ctx, dedupByGroupArtifact: true);
        var installerLibraries = FilterDeduplicateLibraries(rawInstallerLibraries, ctx, dedupByGroupArtifact: false);

        // Merge arguments (returns RuledArgument lists with rules preserved)
        var (mergedGameArgs, mergedJvmArgs) = ArgumentMerger.Merge(sorted);

        // Evaluate argument rules when context provided
        var gameArgs = ctx != null
            ? RulesEvaluator.EvaluateArguments(mergedGameArgs, ctx).ToList()
            : mergedGameArgs.SelectMany(a => a.Values).ToList();

        var jvmArgs = ctx != null
            ? RulesEvaluator.EvaluateArguments(mergedJvmArgs, ctx).ToList()
            : mergedJvmArgs.SelectMany(a => a.Values).ToList();

        // Standard JVM args with placeholders (resolved at launch time)
        // These are always included (no rules apply to them)
        jvmArgs.Add("-Djava.library.path=${natives_directory}");
        jvmArgs.Add("-Dorg.lwjgl.system.SharedLibraryExtractPath=${natives_directory}");
        jvmArgs.Add("-Dio.netty.native.workdir=${natives_directory}");

        var traits = sorted
            .Where(c => c.Traits != null)
            .SelectMany(c => c.Traits!)
            .ToHashSet();

        // AssetIndex, JavaRequirement from lowest-order component
        var baseComponent = sorted.First();
        var javaRequirement = baseComponent.JavaRequirement;
        var assetIndex = baseComponent.AssetIndex;
        // URL, digest and size are taken from the same component. Picking each independently
        // could pair a digest from one component with a URL from another, which would fail
        // verification on every download.
        var mainJarComponent = sorted.FirstOrDefault(c => c.MainJarUrl != null);

        // Agents: from all fragments (no rules, always included)
        var agents = sorted
            .Where(c => c.Fragment?.Agents != null)
            .SelectMany(c => c.Fragment!.Agents)
            .Distinct()
            .ToList();

        return new LaunchProfile
        {
            MainClass = mainClass ?? (traits.Contains("legacyLaunch")
                ? "net.minecraft.client.Minecraft"
                : "net.minecraft.client.main.Main"),
            Tier = tier,
            GameArguments = gameArgs.AsReadOnly(),
            JvmArguments = jvmArgs.AsReadOnly(),
            Libraries = libraries,
            InstallerLibraries = installerLibraries,
            ClientJarUrl = mainJarComponent?.MainJarUrl,
            ClientJarSha1 = mainJarComponent?.MainJarSha1,
            ClientJarSize = mainJarComponent?.MainJarSize,
            Traits = traits.AsReadOnly(),
            AssetIndex = assetIndex,
            JavaRequirement = javaRequirement,
            Agents = agents.AsReadOnly(),
            ModuleLibraries = moduleLibraries,
            // OR across fragments: one component that needs the installer's processors makes the
            // merged launch impossible without them, regardless of what the others declare.
            RequiresInstallerProcessing =
                sorted.Any(c => c.Fragment?.RequiresInstallerProcessing == true),
            // The loader is the only component that carries an installer; last non-null wins, the
            // same rule as main class and tier.
            Installer = sorted
                .Select(c => c.Fragment?.Installer)
                .LastOrDefault(installer => installer != null),
        };
    }

    /// <summary>Extract all libraries from a fragment selector without deduplication.
    /// Returns tuples of (library, componentOrder) for downstream filtering + dedup.</summary>
    private static List<(LibraryEntry library, int componentOrder)> ExtractLibrariesRaw(
        List<MetaComponent> sorted,
        Func<LaunchFragment?, IReadOnlyList<LibraryEntry>> selector)
    {
        var result = new List<(LibraryEntry, int)>();
        foreach (var c in sorted)
        {
            var libs = selector(c.Fragment);
            if (libs == null || libs.Count == 0) continue;
            foreach (var lib in libs)
                result.Add((lib, c.Order));
        }
        return result;
    }

    /// <summary>Filter (by rules when a context is provided) then deduplicate a raw library list.
    /// <para>Filtering keeps each entry paired with the component order it arrived with. A
    /// Name→order dictionary cannot: Mojang publishes some LWJGL versions as two entries under
    /// one coordinate, so a name maps to more than one entry and the native payload would
    /// silently inherit the jar entry's order — inverting which component wins.</para></summary>
    private static IReadOnlyList<LibraryEntry> FilterDeduplicateLibraries(
        List<(LibraryEntry library, int componentOrder)> raw,
        EvaluationContext? ctx,
        bool dedupByGroupArtifact)
    {
        if (raw.Count == 0) return [];

        List<(LibraryEntry library, int componentOrder)> candidates;
        if (ctx == null)
        {
            // No rule evaluation: deduplicate the raw list directly.
            candidates = raw;
        }
        else
        {
            candidates = new List<(LibraryEntry, int)>(raw.Count);
            foreach (var entry in raw)
            {
                if (RulesEvaluator.IsAllowed(entry.library.Rules, ctx))
                    candidates.Add(entry);
            }
        }

        return dedupByGroupArtifact
            ? LibraryDeduplicator.DeduplicateByGroupArtifact(candidates)
            : LibraryDeduplicator.DeduplicateByFullCoordinate(candidates);
    }
}
