using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Sources.Upstream.Mojang.Json;

namespace ReLib.Meta.Sources.Upstream.Shared;

/// <summary>
/// Maps a <see cref="PistonVersionJson"/> (Mojang-format version JSON) to a
/// <see cref="MetaComponent"/>. All loaders (Fabric, Quilt, Forge, NeoForge) and vanilla
/// Mojang use this same JSON format, differing only in Uid, version, and Kind.
/// </summary>
internal static class PistonComponentMapper
{
    /// <summary>
    /// Map a Mojang-format version JSON to a MetaComponent.
    /// </summary>
    /// <param name="json">Parsed version JSON.</param>
    /// <param name="uid">Component UID (e.g. "net.minecraft", "net.fabricmc.fabric-loader").</param>
    /// <param name="version">Component version string.</param>
    /// <param name="name">Display name.</param>
    /// <param name="kind">Component kind (Game or Loader).</param>
    /// <param name="order">Merge order. Vanilla -2, loaders 5-10.</param>
    /// <param name="uidPrefix">Optional: If set, prepended to library names that lack a group prefix.</param>
    /// <param name="sourceName">Source name used when a malformed field is refused.</param>
    /// <param name="requiresInstallerProcessing">True when the loader's official installer
    /// processors must run before this profile can start (upstream Forge/NeoForge 1.13+).</param>
    public static MetaComponent MapToComponent(
        PistonVersionJson json,
        string uid,
        string version,
        string name,
        ComponentKind kind,
        int order = 10,
        string? uidPrefix = null,
        string sourceName = "upstream",
        bool requiresInstallerProcessing = false)
    {
        if (string.IsNullOrWhiteSpace(json.MainClass))
            throw new MalformedResponseException(
                sourceName, $"version '{version}' published no mainClass");

        var fragment = new LaunchFragment
        {
            MainClass = json.MainClass,
            Tier = LaunchTierRules.DetermineTier(json.MainClass),
            LegacyArguments = json.MinecraftArguments,
            GameArguments = ParseArguments(json.Arguments?.Game, sourceName),
            JvmArguments = ParseArguments(json.Arguments?.Jvm, sourceName),
            Libraries = MapLibraries(json.Libraries, uidPrefix, sourceName),
            RequiresInstallerProcessing = requiresInstallerProcessing,
        };

        JavaRequirement? javaReq = null;
        if (json.JavaVersion != null)
        {
            javaReq = new JavaRequirement
            {
                MajorVersions = json.JavaVersion.MajorVersion > 0
                    ? new[] { json.JavaVersion.MajorVersion }.ToList().AsReadOnly()
                    : [],
                ComponentName = json.JavaVersion.Component,
            };
        }

        AssetEntry? asset = null;
        if (json.AssetIndex is { } index)
        {
            // The oldest versions omit a pointer entirely; a pointer that names a file must also
            // publish a digest, a URL and both sizes, because those are what the plan promises.
            if (index.Id is not null && index.Sha1 is not null && index.Url is not null)
            {
                if (index.Size is not { } size || size < 0)
                    throw new MalformedResponseException(
                        sourceName, $"asset index '{index.Id}' published no valid byte size");
                if (index.TotalSize is not { } totalSize || totalSize < 0)
                    throw new MalformedResponseException(
                        sourceName, $"asset index '{index.Id}' published no valid total byte size");

                asset = new AssetEntry
                {
                    Id = index.Id,
                    Sha1 = index.Sha1,
                    Size = size,
                    TotalSize = totalSize,
                    Url = index.Url,
                };
            }
        }

        var requires = new List<MetaRequirement>();
        if (json.InheritsFrom is { Length: > 0 } inherits)
        {
            requires.Add(new MetaRequirement
            {
                Uid = WellKnownUids.Minecraft,
                ExactVersion = inherits,
            });
        }

        return new MetaComponent
        {
            Uid = uid,
            Version = version,
            Name = name,
            Kind = kind,
            FormatVersion = 1,
            Order = order,
            Requires = requires.AsReadOnly(),
            JavaRequirement = kind == ComponentKind.Game ? javaReq : null,
            AssetIndex = kind == ComponentKind.Game ? asset : null,
            MainJarUrl = kind == ComponentKind.Game ? json.Downloads?.Client?.Url : null,
            MainJarSha1 = kind == ComponentKind.Game ? json.Downloads?.Client?.Sha1 : null,
            MainJarSize = kind == ComponentKind.Game ? json.Downloads?.Client?.Size : null,
            Fragment = fragment,
            ReleaseTime = json.ReleaseTime,
            ReleaseType = json.Type,
        };
    }

    private static IReadOnlyList<RuledArgument> ParseArguments(
        List<PistonArgumentJson>? args, string sourceName)
    {
        if (args == null) return [];
        return args
            .Where(a => a.Value is { Count: > 0 })
            .Select(a => new RuledArgument
            {
                Values = a.Value!.AsReadOnly(),
                Rules = a.Rules?.Select(rule => MapRule(rule, sourceName)).ToList().AsReadOnly() ?? [],
            })
            .ToList()
            .AsReadOnly();
    }

    /// <summary>Does a library-level URL point at an artifact rather than a repository root?
    /// Decided by the last path segment's extension, the same way the meta-launcher mapper does.</summary>
    private static bool IsDirectArtifactUrl(string url)
    {
        var pathStart = url.AsSpan().LastIndexOf('/');
        if (pathStart < 0) return false;
        var fileName = url.AsSpan()[(pathStart + 1)..];
        var dot = fileName.LastIndexOf('.');
        if (dot < 0) return false;
        var ext = fileName[(dot + 1)..];
        return ext is "jar" or "zip" or "pom";
    }

    private static LaunchRule MapRule(PistonRuleJson rule, string sourceName)
    {
        // A rule with no action neither allows nor disallows, and guessing either way is how a
        // native for the wrong platform gets installed.
        if (string.IsNullOrWhiteSpace(rule.Action))
            throw new MalformedResponseException(
                sourceName, "a rule published no action, so it decides nothing");

        // Carry the whole features map through: both polarities are meaningful, and a rule can
        // constrain more than one feature at once. Dropping false-valued entries (or keeping
        // only the first key) would silently widen the rule.
        IReadOnlyDictionary<string, bool>? features =
            rule.Features is { Count: > 0 } ? new Dictionary<string, bool>(rule.Features) : null;

        return new LaunchRule
        {
            Action = rule.Action,
            OsName = rule.Os?.Name,
            OsVersion = rule.Os?.Version,
            OsArch = rule.Os?.Arch,
            Features = features,
        };
    }

    internal static IReadOnlyList<LibraryEntry> MapLibraries(
        List<PistonLibraryJson>? libs,
        string? uidPrefix = null,
        string sourceName = "upstream")
    {
        if (libs == null) return [];

        return libs.Select(l =>
        {
            // The Maven coordinate is the only thing that says where a library's bytes go, so a
            // library without one is refused rather than dropped or placed at an empty path.
            if (string.IsNullOrWhiteSpace(l.Name))
                throw new MalformedResponseException(
                    sourceName, "a library published no Maven coordinate to place it by");

            var name = l.Name;

            // Some loader profiles omit the group prefix for self-referencing libraries;
            // prepend the loader's uidPrefix if one is configured and the name has no colon.
            if (uidPrefix != null && !name.Contains(':', StringComparison.Ordinal))
                name = $"{uidPrefix}:{name}";

            var entry = new LibraryEntry { Name = name };

            if (l.Downloads?.Artifact?.Url != null)
            {
                entry = entry with
                {
                    Url = l.Downloads.Artifact.Url,
                    Sha1 = l.Downloads.Artifact.Sha1,
                    Size = l.Downloads.Artifact.Size,
                };
            }

            // Library-level "url". In the Mojang/Forge family this is normally a Maven repository
            // *base* (e.g. "https://maven.minecraftforge.net/") used for libraries with no
            // downloads.artifact block — assigning it to Url, which means "direct artifact URL",
            // would make the installer fetch the repository root instead of the jar. Some
            // profiles do put a full artifact URL there, so the last path segment decides.
            if (entry.Url == null && entry.MavenBaseUrl == null && l.Url != null)
            {
                entry = IsDirectArtifactUrl(l.Url)
                    ? entry with { Url = l.Url }
                    : entry with { MavenBaseUrl = l.Url };
            }

            if (l.Natives != null)
            {
                entry = entry with
                {
                    Natives = new NativeLibrarySpec { Natives = l.Natives.AsReadOnly() },
                };
            }

            if (l.Rules != null)
            {
                // One mapping path per wire format — reuse MapRule (allow-default action,
                // true-valued feature filter) instead of a drifted inline copy.
                entry = entry with
                {
                    Rules = l.Rules.Select(rule => MapRule(rule, sourceName)).ToList().AsReadOnly(),
                };
            }
            // Legacy Mojang natives carry an "extract.exclude" list (e.g. "META-INF/")
            if (l.Extract?.Exclude is { Count: > 0 })
            {
                entry = entry with { ExtractExcludes = l.Extract.Exclude.AsReadOnly() };
            }

            // Classifier downloads for native libraries
            if (l.Downloads?.Classifiers is { Count: > 0 })
            {
                entry = entry with
                {
                    Classifiers = l.Downloads.Classifiers
                        .Where(c => !string.IsNullOrWhiteSpace(c.Value?.Url))
                        .ToDictionary(c => c.Key, c => new ClassifierEntry
                        {
                            Url = c.Value.Url!,
                            Sha1 = c.Value.Sha1,
                            Path = c.Value.Path,
                            Size = c.Value.Size,
                        })
                        .AsReadOnly(),
                };
            }

            return entry;
        }).ToList().AsReadOnly();
    }
}
