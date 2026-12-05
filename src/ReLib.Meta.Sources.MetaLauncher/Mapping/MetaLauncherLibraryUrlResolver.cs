using System.Linq;

namespace ReLib.Meta.Sources.MetaLauncher.Mapping;

using Json;
using ReLib.Meta.Abstractions.Libraries;

/// <summary>Resolves meta-launcher library JSON to Abstractions LibraryEntry (Type A/B/C).</summary>
internal static class MetaLauncherLibraryUrlResolver
{
    /// <summary>
    /// Type A: full artifact in downloads.artifact → FromDirectUrl.
    /// Type B: url present, but no downloads.artifact → FromMavenCoordinate with url as base.
    /// Type C: neither → FromMavenCoordinate with DefaultRepositories.LibrariesMinecraftNet.
    /// </summary>
    public static LibraryEntry Resolve(MetaLauncherLibraryJson json)
    {
        if (json.Name == null)
            throw new InvalidOperationException("Library name is required");

        LibraryEntry entry;

        // Type A: artifact has direct URL. When the artifact path carries a non-.jar extension
        // (e.g. mcp_config "...@zip"), append the extension to the Maven coordinate so that
        // MavenToRelativePath can produce the correct on-disk path without needing a raw path
        // override on the abstraction.
        if (json.Downloads?.Artifact?.Url != null)
        {
            var a = json.Downloads.Artifact;
            var name = NormalizeExtension(json.Name, a.Path);
            entry = LibraryEntry.FromDirectUrl(name, Https(a.Url), a.Sha1, a.Sha256, a.Size);
        }
        // Type B: library-level URL.
        //
        // Some meta-launcher metadata (particularly LWJGL 2.x and other legacy components) stores
        // a full direct download URL in the `url` field — not a Maven repository base URL.
        // Treating it as a Maven base URL would double the path (e.g.
        // ".../lwjgl-2.9.4.jar/org/lwjgl/.../lwjgl-2.9.4.jar"), producing a 404.
        //
        // Heuristic: if the URL ends with a known archive extension, it's a direct artifact
        // URL.  Otherwise treat it as a Maven repository base URL.
        else if (json.Url != null)
        {
            entry = IsDirectArtifactUrl(json.Url)
                ? LibraryEntry.FromDirectUrl(json.Name, Https(json.Url))
                : LibraryEntry.FromMavenCoordinate(json.Name, Https(json.Url));
        }
        // Type C: no URL at all.
        //
        // Some legacy artifacts (jinput-platform, lwjgl-platform) exist only as
        // classifier-specific native JARs — the main JAR was never published.
        // These have a Natives spec but no URL.  Leave both Url and MavenBaseUrl
        // null so the caller can distinguish "no download needed" from "use default repo".
        else if (json.Natives != null)
        {
            // Native-only artifact: no main JAR to download.
            entry = new LibraryEntry { Name = json.Name };
        }
        else
        {
            entry = LibraryEntry.FromMavenCoordinate(json.Name, DefaultRepositories.LibrariesMinecraftNet);
            // Many old Forge/NeoForge dependencies aren't on LibrariesMinecraftNet
            // but are on MavenForgeNet.  Flag the fallback so the installer tries both.
            entry = entry with { FallbackBaseUrls = new[] { DefaultRepositories.MavenForgeNet } };
        }

        // Rules (OS/feature-based library inclusion)
        if (json.Rules is { Count: > 0 })
        {
            entry = entry with { Rules = MapRules(json.Rules).AsReadOnly() };
        }

        // Natives (OS→classifier mapping for native library variants)
        if (json.Natives != null)
        {
            entry = entry with
            {
                Natives = new NativeLibrarySpec
                {
                    Natives = new Dictionary<string, string>(json.Natives).AsReadOnly(),
                },
            };
        }

        // Extract excludes (files to skip during native extraction)
        if (json.Extract?.Exclude is { Count: > 0 })
        {
            entry = entry with { ExtractExcludes = json.Extract.Exclude.AsReadOnly() };
        }

        // Classifier artifacts (per-platform native download URLs and hashes).
        // meta-launcher metadata carries these in downloads.classifiers, e.g.:
        //   "classifiers": { "natives-linux": { "url": "...", "sha1": "...", "path": "..." } }
        // GameFileExtractor uses these to produce correctly-hashed native entries instead of
        // reusing the main artifact's URL/hash.
        if (json.Downloads?.Classifiers is { Count: > 0 })
        {
            entry = entry with
            {
                Classifiers = json.Downloads.Classifiers
                    .Select(kv => (kv.Key, kv.Value))
                    .Where(t => t.Value is { Url: not null })
                    .ToDictionary(
                        t => t.Key,
                        t => new ClassifierEntry
                        {
                            Url = Https(t.Value.Url!),
                            Sha1 = t.Value.Sha1,
                            Path = t.Value.Path,
                            Size = t.Value.Size,
                        })
                    .AsReadOnly(),
            };
        }

        return entry;
    }

    /// <summary>Convert meta-launcher rule JSON to the canonical LaunchRule abstraction.</summary>
    internal static LaunchRule MapRule(MetaLauncherRuleJson json)
    {
        // Carry the whole features map through — e.g. {"features": {"is_demo_user": true}}.
        // Both polarities matter and a rule may constrain several features, so the map is
        // copied verbatim rather than collapsed to a single key.
        IReadOnlyDictionary<string, bool>? features =
            json.Features is { Count: > 0 } ? new Dictionary<string, bool>(json.Features) : null;

        return new LaunchRule
        {
            Action = json.Action ?? "allow",
            OsName = json.Os?.Name,
            OsVersion = json.Os?.Version,
            OsArch = json.Os?.Arch,
            Features = features,
        };
    }

    private static List<LaunchRule> MapRules(List<MetaLauncherRuleJson> rules)
        => rules.Select(MapRule).ToList();

    /// <summary>Extract the file extension from <paramref name="artifactPath"/> and append it
    /// to the Maven coordinate as <c>@ext</c> when it differs from <c>.jar</c>. This lets
    /// <c>MavenToRelativePath</c> derive the correct on-disk path for artifacts like
    /// <c>mcp_config@zip</c> without needing a raw path override on the core type.</summary>
    private static string NormalizeExtension(string mavenName, string? artifactPath)
    {
        if (string.IsNullOrEmpty(artifactPath))
            return mavenName;

        var ext = Path.GetExtension(artifactPath.AsSpan());
        if (ext.IsEmpty || ext.SequenceEqual(".jar"))
            return mavenName;

        // If the name already has an @extension, don't override it
        if (mavenName.Contains('@', StringComparison.Ordinal))
            return mavenName;

        return $"{mavenName}@{ext[1..].ToString()}";
    }

    /// <summary>Check whether a URL points directly to an artifact file (and thus should be
    /// used as-is) rather than to a Maven repository root.
    ///
    /// meta-launcher metadata for legacy components (LWJGL 2.x, jinput, etc.) often stores full
    /// download URLs in the <c>url</c> field instead of a Maven base URL. Detecting these
    /// prevents the URL from being doubled when <c>MavenPathToUrl</c> appends the relative path.</summary>
    /// <summary>Upgrade an <c>http://</c> library URL to <c>https://</c>. Some meta-repository
    /// entries still carry plaintext URLs (LiteLoader's <c>repo.liteloader.com</c>, a few legacy
    /// components); every such host serves the same path over TLS, and a launcher that verifies
    /// each byte against a digest must still not fetch the bytes a digest is derived from over a
    /// tamperable channel. A non-http URL is returned unchanged.</summary>
    private static string Https(string url) =>
        url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? string.Concat("https://", url.AsSpan("http://".Length))
            : url;

    private static bool IsDirectArtifactUrl(string url)
    {
        // Check the last path segment for a known archive extension.
        var pathStart = url.AsSpan().LastIndexOf('/');
        if (pathStart < 0) return false;
        var fileName = url.AsSpan()[(pathStart + 1)..];
        var dot = fileName.LastIndexOf('.');
        if (dot < 0) return false;
        var ext = fileName[(dot + 1)..];
        return ext is "jar" or "zip" or "pom";
    }
}
