using System.Text.Json;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Sources.Upstream.LiteLoader.Client;
using ReLib.Meta.Sources.Upstream.LiteLoader.Json;
using ReLib.Meta.Sources.Upstream.Shared;

namespace ReLib.Meta.Sources.Upstream.LiteLoader;

/// <summary>
/// IMetaSource for LiteLoader. Fetches metadata from <c>dl.liteloader.com</c>.
/// Component UID: <c>com.mumfrey.liteloader</c>.
/// Version format: <c>{mcVersion}-{loaderVersion}</c> (e.g. "1.12.2-1.12.2-SNAPSHOT").
/// Requires: <c>net.minecraft</c> with the targeted game version.
/// Uses LaunchWrapper tier with --tweakClass for the tweaker specified in the manifest.
/// </summary>
public sealed class LiteLoaderMetaSource : IMetaSource
{
    private readonly ILiteLoaderClient _client;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal const string LiteLoaderUid = "com.mumfrey.liteloader";
    internal const string MinecraftUid = "net.minecraft";
    internal const string LaunchWrapperMainClass = "net.minecraft.launchwrapper.Launch";
    internal const string DefaultBaseUrl = "https://repo.liteloader.com/";

    // Some libraries are only available on LiteLoader's repo
    private static readonly HashSet<string> LiteLoaderOnlyLibs = new(StringComparer.OrdinalIgnoreCase)
    {
        "org.ow2.asm:asm-all:5.2",
        "org.ow2.asm:asm-all:4.1",
    };

    /// <param name="client">LiteLoader manifest HTTP client.</param>
    public LiteLoaderMetaSource(ILiteLoaderClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    /// <summary>List all LiteLoader versions from the manifest (releases + snapshots).</summary>
    public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        var manifest = await FetchManifestAsync(ct).ConfigureAwait(false);

        if (manifest?.Versions == null || manifest.Versions.Count == 0)
            return [];

        var results = new List<MetaComponentRef>();
        foreach (var (mcVersion, mcEntry) in manifest.Versions)
        {
            AddStream(results, mcVersion, mcEntry.Artefacts, isSnapshot: false);
            AddStream(results, mcVersion, mcEntry.Snapshots, isSnapshot: true);
        }

        return results.AsReadOnly();
    }

    /// <summary>Fetch a LiteLoader component for uid+version ("mc-version" format).</summary>
    public async Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        if (uid != LiteLoaderUid)
            return null;

        if (!TryParseVersion(version, out var mcVersion, out var loaderVersion))
            return null;

        var manifest = await FetchManifestAsync(ct).ConfigureAwait(false);
        if (manifest?.Versions == null) return null;

        if (!manifest.Versions.TryGetValue(mcVersion!, out var mcEntry))
            return null;

        var build = FindBuild(mcEntry, loaderVersion!);
        if (build == null) return null;

        return BuildComponent(mcVersion!, loaderVersion!, build, GetStreamLibraries(mcEntry));
    }

    private async Task<LiteLoaderManifestJson?> FetchManifestAsync(CancellationToken ct)
    {
        var manifestJson = await _client.GetManifestAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<LiteLoaderManifestJson>(manifestJson, JsonOptions);
    }

    private static void AddStream(
        List<MetaComponentRef> results, string mcVersion,
        LiteLoaderStreamJson? stream, bool isSnapshot)
    {
        if (stream?.Artifacts == null) return;

        foreach (var (_, builds) in stream.Artifacts)
        {
            foreach (var (key, build) in builds)
            {
                // "latest" is an alias for the newest build — skip to avoid duplicates.
                if (key.Equals("latest", StringComparison.OrdinalIgnoreCase) || build.Version == null)
                    continue;

                results.Add(CreateRef(mcVersion, build, isSnapshot));
            }
        }
    }

    private static MetaComponentRef CreateRef(string mcVersion, LiteLoaderBuildJson build, bool isSnapshot)
    {
        var versionStr = GetVersionString(mcVersion, build.Version!);
        return new MetaComponentRef
        {
            Uid = LiteLoaderUid,
            Version = versionStr,
            Name = $"LiteLoader {build.Version}",
            Kind = ComponentKind.Loader,
            ReleaseType = isSnapshot ? "snapshot" : "release",
            Recommended = !isSnapshot,
        };
    }

    private static bool IsDirectArtifactUrl(string url)
    {
        var slash = url.LastIndexOf('/');
        var fileName = slash >= 0 ? url[(slash + 1)..] : url;
        var dot = fileName.LastIndexOf('.');
        if (dot < 0) return false;
        var extension = fileName[(dot + 1)..];
        return extension is "jar" or "zip" or "pom";
    }

    internal static string GetVersionString(string mcVersion, string loaderVersion)
        => $"{mcVersion}-{loaderVersion}";

    internal static bool TryParseVersion(string version, out string? mcVersion, out string? loaderVersion)
    {
        mcVersion = null;
        loaderVersion = null;

        // Split at the first hyphen: MC version is before, loader version is after
        // MC versions like "1.8.9", loader versions like "1.12.2-SNAPSHOT".
        var firstHyphen = version.IndexOf('-', StringComparison.Ordinal);
        if (firstHyphen <= 0) return false;

        mcVersion = version[..firstHyphen];
        loaderVersion = version[(firstHyphen + 1)..];
        return !string.IsNullOrEmpty(mcVersion) && !string.IsNullOrEmpty(loaderVersion);
    }

    /// <summary>Locate a build whose version matches across both streams.</summary>
    private static LiteLoaderBuildJson? FindBuild(LiteLoaderMcVersionJson mcEntry, string loaderVersion)
    {
        foreach (var stream in new[] { mcEntry.Artefacts, mcEntry.Snapshots })
        {
            if (stream?.Artifacts == null) continue;
            foreach (var builds in stream.Artifacts.Values)
            {
                foreach (var build in builds.Values)
                {
                    if (build.Version == loaderVersion)
                        return build;
                }
            }
        }

        return null;
    }

    /// <summary>All shared libraries from both streams (deduplicated by name).</summary>
    private static List<LiteLoaderLibraryJson> GetStreamLibraries(LiteLoaderMcVersionJson mcEntry)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<LiteLoaderLibraryJson>();

        foreach (var stream in new[] { mcEntry.Artefacts, mcEntry.Snapshots })
        {
            if (stream?.Libraries == null) continue;
            foreach (var lib in stream.Libraries)
            {
                if (lib.Name == null) continue;
                if (seen.Add(lib.Name))
                    result.Add(lib);
            }
        }

        return result;
    }

    private static MetaComponent BuildComponent(
        string mcVersion, string loaderVersion,
        LiteLoaderBuildJson build, List<LiteLoaderLibraryJson> sharedLibraries)
    {
        var libraries = new List<LibraryEntry>
        {
            new()
            {
                Name = $"com.mumfrey:liteloader:{loaderVersion}",
                // The manifest value is a repository root, not the artifact itself. Assigning it
                // to Url made the downloader fetch the directory page into the loader jar.
                MavenBaseUrl = LiteLoaderEndpoints.DefaultDownloadServer,
            },
        };

        // Add the shared stream libraries, then the build-specific ones.
        foreach (var lib in sharedLibraries.Concat(build.Libraries ?? []))
        {
            if (lib.Name == null) continue;

            var url = LiteLoaderOnlyLibs.Contains(lib.Name) ? DefaultBaseUrl : lib.Url;
            url ??= DefaultBaseUrl;
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                url = string.Concat("https://", url.AsSpan("http://".Length));

            // LiteLoader's manifest `url` is documented and used as a Maven repository root.
            // A direct artifact URL is still accepted for a future shape that supplies one.
            libraries.Add(IsDirectArtifactUrl(url)
                ? LibraryEntry.FromDirectUrl(lib.Name, url)
                : new LibraryEntry { Name = lib.Name, MavenBaseUrl = url });
        }

        // Build game arguments with --tweakClass
        var gameArgs = new List<string> { "--tweakClass", build.TweakClass ?? "" };

        var fragment = new LaunchFragment
        {
            MainClass = LaunchWrapperMainClass,
            Tier = LaunchTierRules.DetermineTier(LaunchWrapperMainClass) ?? LaunchTier.LaunchWrapper,
            Libraries = libraries.AsReadOnly(),
            GameArguments =
            [
                new RuledArgument { Values = gameArgs.AsReadOnly(), Rules = [] },
            ],
        };

        var versionStr = GetVersionString(mcVersion, loaderVersion);

        return new MetaComponent
        {
            Uid = LiteLoaderUid,
            Version = versionStr,
            Name = $"LiteLoader {loaderVersion}",
            Kind = ComponentKind.Loader,
            FormatVersion = 1,
            Order = 5,
            Requires =
            [
                new MetaRequirement { Uid = MinecraftUid, ExactVersion = mcVersion },
            ],
            Fragment = fragment,
        };
    }
}
