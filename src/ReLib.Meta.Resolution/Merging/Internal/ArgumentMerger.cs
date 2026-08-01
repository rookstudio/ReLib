namespace ReLib.Meta.Resolution.Merging.Internal;

using ReLib.Meta.Abstractions.Components;

/// <summary>Merges game and JVM arguments from multiple components.
/// Produces merged <see cref="RuledArgument"/> lists — rules are preserved and
/// evaluated later by the <see cref="ProfileMerger"/> via <c>RulesEvaluator</c>.</summary>
internal static class ArgumentMerger
{
    // Known vanilla flags that get duplicated when both net.minecraft
    // and forge/loader components provide minecraftArguments.
    // We deduplicate by key: the highest-order component's value wins.
    private static readonly HashSet<string> KnownVanillaFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "--username", "--version", "--gameDir", "--assetsDir", "--assetIndex",
        "--uuid", "--accessToken", "--userType", "--versionType",
        "--width", "--height", "--fullscreen",
        "--server", "--port",
    };

    /// <summary>
    /// Merge arguments from all components, sorted by Order ascending.
    /// Returns <b>unevaluated</b> RuledArgument lists — rules are preserved for later
    /// evaluation by the ProfileMerger.
    ///
    /// Handles:
    /// - LegacyArguments: flat string split by spaces, deduplicated by known flag keys,
    ///   returned as a single RuledArgument with no rules.
    /// - GameArguments: RuledArgument lists from each fragment, concatenated
    /// - JvmArguments: RuledArgument lists from each fragment, concatenated
    /// - Tweakers: each sends "--tweakClass" with the tweaker value (no rules)
    /// - Agents: each sends "-javaagent:" with the agent value (no rules, added to jvm)
    /// - LaunchTarget: appended as "--launchTarget" with the target value (no rules)
    /// </summary>
    public static (List<RuledArgument> gameArgs, List<RuledArgument> jvmArgs) Merge(
        IReadOnlyList<MetaComponent> sortedComponents)
    {
        var gameArgs = new List<RuledArgument>();
        var jvmArgs = new List<RuledArgument>();

        // Track known flag positions for dedup: flag → position in gameArgs
        var knownPositions = new Dictionary<string, int>(KnownVanillaFlags.Count);

        foreach (var component in sortedComponents)
        {
            var fragment = component.Fragment;
            if (fragment == null) continue;

            // LegacyArguments: split and add as one RuledArgument with no rules
            if (fragment.LegacyArguments != null)
            {
                var flatArgs = new List<string>();
                var parts = fragment.LegacyArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                AddLegacyArgs(flatArgs, parts, knownPositions);

                if (flatArgs.Count > 0)
                    gameArgs.Add(RuledArgument.FromValues(flatArgs));
            }

            // Structured game arguments (with rules preserved)
            if (fragment.GameArguments != null)
                gameArgs.AddRange(fragment.GameArguments);

            // Structured JVM arguments (with rules preserved)
            if (fragment.JvmArguments != null)
                jvmArgs.AddRange(fragment.JvmArguments);

            // Tweakers — no rules, always included
            if (fragment.Tweakers != null)
            {
                foreach (var tweaker in fragment.Tweakers)
                {
                    gameArgs.Add(RuledArgument.FromValues("--tweakClass", tweaker));
                }
            }

            // Agents — no rules, always included, added to jvm args
            if (fragment.Agents != null)
            {
                foreach (var agent in fragment.Agents)
                {
                    jvmArgs.Add(RuledArgument.FromValues($"-javaagent:{agent}"));
                }
            }

            // LaunchTarget — no rules, always included
            if (fragment.LaunchTarget != null)
            {
                gameArgs.Add(RuledArgument.FromValues("--launchTarget", fragment.LaunchTarget));
            }
        }

        return (gameArgs, jvmArgs);
    }

    private static void AddLegacyArgs(
        List<string> gameArgs,
        string[] parts,
        Dictionary<string, int> knownPositions)
    {
        for (int i = 0; i < parts.Length; i++)
        {
            var flag = parts[i];
            var isKnownVanilla = KnownVanillaFlags.Contains(flag);

            if (isKnownVanilla && i + 1 < parts.Length)
            {
                // Known flag: if already present, replace the value at that position
                if (knownPositions.TryGetValue(flag, out var pos))
                {
                    // Replace value (flag is at pos, value at pos+1)
                    if (pos + 1 < gameArgs.Count)
                        gameArgs[pos + 1] = parts[i + 1];
                }
                else
                {
                    knownPositions[flag] = gameArgs.Count;
                    gameArgs.Add(flag);
                    gameArgs.Add(parts[i + 1]);
                }
                i++; // skip value
            }
            else
            {
                // Non-vanilla flag or unknown: just append
                gameArgs.Add(flag);
            }
        }
    }
}
