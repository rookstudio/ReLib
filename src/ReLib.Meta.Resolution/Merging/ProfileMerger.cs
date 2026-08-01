namespace ReLib.Meta.Resolution.Merging;

using ReLib.Meta.Resolution.Merging.Internal;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Evaluation;

/// <summary>Merges multiple MetaComponent instances into a single LaunchProfile.</summary>
public sealed class ProfileMerger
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
    public LaunchProfile Merge(IReadOnlyList<MetaComponent> components, EvaluationContext? ctx = null)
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
        var clientJarUrl = sorted.Select(c => c.MainJarUrl).FirstOrDefault(u => u != null);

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
            ClientJarUrl = clientJarUrl,
            Traits = traits.AsReadOnly(),
            AssetIndex = assetIndex,
            JavaRequirement = javaRequirement,
            Agents = agents.AsReadOnly(),
            ModuleLibraries = moduleLibraries,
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
    /// Uses a <c>Name → componentOrder</c> dictionary built once from <paramref name="raw"/> to
    /// avoid the O(N·M) <c>.First()</c> re-lookup pattern.</summary>
    private static IReadOnlyList<LibraryEntry> FilterDeduplicateLibraries(
        List<(LibraryEntry library, int componentOrder)> raw,
        EvaluationContext? ctx,
        bool dedupByGroupArtifact)
    {
        if (raw.Count == 0) return [];

        if (ctx == null)
        {
            // No rule evaluation: deduplicate directly.
            return dedupByGroupArtifact
                ? LibraryDeduplicator.DeduplicateByGroupArtifact(raw)
                : LibraryDeduplicator.DeduplicateByFullCoordinate(raw);
        }

        // Build a Name→componentOrder dictionary for O(1) re-lookup after filtering.
        var orderByName = new Dictionary<string, int>(raw.Count, StringComparer.Ordinal);
        foreach (var (lib, order) in raw)
        {
            if (lib.Name != null && !orderByName.ContainsKey(lib.Name))
                orderByName[lib.Name] = order;
        }

        var filtered = RulesEvaluator.FilterLibraries(raw.Select(t => t.library), ctx)
            .Select(lib => (lib, orderByName.TryGetValue(lib.Name, out var order) ? order : 0))
            .ToList();

        return dedupByGroupArtifact
            ? LibraryDeduplicator.DeduplicateByGroupArtifact(filtered)
            : LibraryDeduplicator.DeduplicateByFullCoordinate(filtered);
    }
}
