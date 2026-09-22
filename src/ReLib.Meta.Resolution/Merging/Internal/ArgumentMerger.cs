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
    /// - LegacyArguments: flat strings split by spaces, merged across <em>all</em> components
    ///   into one shared token list so a known vanilla flag declared twice keeps a single
    ///   occurrence whose value comes from the highest-order component. The merged list is
    ///   emitted as one RuledArgument (no rules) at the position of the first component that
    ///   declared legacy arguments, which keeps its ordering relative to tweakers and
    ///   --launchTarget unchanged.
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

        // Track known flag positions for dedup: flag → position in legacyFlat.
        // The position table and the token list it indexes into MUST span every component:
        // a per-component list would leave the table pointing into a previous, already-emitted
        // list, and every known flag a later component redeclared would be dropped instead of
        // overriding — the exact opposite of "the highest-order component's value wins".
        var knownPositions = new Dictionary<string, int>(KnownVanillaFlags.Count);
        var legacyFlat = new List<string>();
        int? legacySlot = null;

        // Known vanilla flags any component already supplies as structured arguments.game tokens.
        // A modern net.minecraft component lists the whole vanilla set this way; a loader that also
        // carries a flat minecraftArguments copy of those same flags (NeoForge and modern Forge do,
        // through ForgeWrapper) must not re-emit them, or the bootstrap's parser sees e.g. --gameDir
        // twice and aborts before the game starts. Loader-specific tokens (--fml.*, --launchTarget)
        // and positionals are never in this set, so they always survive the flat-args dedup below.
        var structuredVanillaFlags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in sortedComponents)
            foreach (var arg in component.Fragment?.GameArguments ?? [])
                foreach (var value in arg.Values)
                    if (KnownVanillaFlags.Contains(value))
                        structuredVanillaFlags.Add(value);

        foreach (var component in sortedComponents)
        {
            var fragment = component.Fragment;
            if (fragment == null) continue;

            // LegacyArguments: accumulate into the shared flat list; emitted below.
            if (fragment.LegacyArguments != null)
            {
                legacySlot ??= gameArgs.Count;
                var parts = fragment.LegacyArguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                AddLegacyArgs(legacyFlat, parts, knownPositions, structuredVanillaFlags);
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

        if (legacySlot != null && legacyFlat.Count > 0)
            gameArgs.Insert(legacySlot.Value, RuledArgument.FromValues(legacyFlat));

        return (gameArgs, jvmArgs);
    }

    /// <summary>Append one component's flat <c>minecraftArguments</c> block into the shared
    /// token list. A known vanilla flag already present has its value overwritten in place, so
    /// the last component processed (highest Order) wins without moving the flag. Anything else
    /// — an unknown flag, a bare positional token such as pre-1.6's
    /// <c>${auth_player_name} ${auth_session}</c>, or a value following an unknown flag — is
    /// appended in declaration order.</summary>
    private static void AddLegacyArgs(
        List<string> flat,
        string[] parts,
        Dictionary<string, int> knownPositions,
        HashSet<string> structuredVanillaFlags)
    {
        for (int i = 0; i < parts.Length; i++)
        {
            var flag = parts[i];
            var isKnownVanilla = KnownVanillaFlags.Contains(flag);

            // A known vanilla flag already supplied as a structured token belongs to the modern
            // arguments.game set (the richer one — it carries clientId, xuid, quickPlay). Drop this
            // flat copy and its value so the option is emitted exactly once.
            if (isKnownVanilla && structuredVanillaFlags.Contains(flag) && i + 1 < parts.Length)
            {
                i++; // skip the duplicated flag's value too
                continue;
            }

            if (isKnownVanilla && i + 1 < parts.Length)
            {
                // Known flag: if already present, replace the value at that position
                if (knownPositions.TryGetValue(flag, out var pos))
                {
                    // Replace value (flag is at pos, value at pos+1)
                    if (pos + 1 < flat.Count)
                        flat[pos + 1] = parts[i + 1];
                }
                else
                {
                    knownPositions[flag] = flat.Count;
                    flat.Add(flag);
                    flat.Add(parts[i + 1]);
                }
                i++; // skip value
            }
            else
            {
                // Non-vanilla flag or unknown: just append
                flat.Add(flag);
            }
        }
    }
}
