using System.Globalization;
using System.Text.Json;
using System.Xml;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Sources.Upstream.Mojang.Json;
using ReLib.Meta.Sources.Upstream.Shared;

namespace ReLib.Meta.Sources.Upstream.Loader;

/// <summary>
/// The single <see cref="IMetaSource"/> for every upstream loader (Fabric, Quilt, Forge,
/// NeoForge). The loader is pure <see cref="LoaderData"/>; this class provides the two
/// source shapes — the knot shape (game-versions index, profile JSON per loader) and the
/// maven shape (Maven metadata index, version JSON extracted from the installer JAR).
/// Component mapping and tier classification live in the shared
/// <see cref="PistonComponentMapper"/> / <see cref="LaunchTierRules"/> — never per loader.
/// </summary>
public sealed class UpstreamLoaderSource : IMetaSource
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly LoaderData _data;
    private readonly HttpClient _http;

    /// <param name="data">Loader definition (knot or maven shape).</param>
    /// <param name="http">HttpClient used for all loader meta requests.</param>
    public UpstreamLoaderSource(LoaderData data, HttpClient http)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    /// <summary>List all loader versions, following the loader's index shape.</summary>
    public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        try
        {
            return _data.IsMavenShape
                ? await GetMavenIndexAsync(ct).ConfigureAwait(false)
                : await GetKnotIndexAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is JsonException or XmlException)
        {
            throw new MalformedResponseException(_data.Uid, ex.Message, ex);
        }
    }

    /// <summary>Fetch a loader component by uid+version (composite profile id for knot loaders).</summary>
    public async Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
    {
        if (uid != _data.Uid)
            return null;

        try
        {
            return _data.IsMavenShape
                ? await GetMavenComponentAsync(version, ct).ConfigureAwait(false)
                : await GetKnotComponentAsync(version, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is JsonException or XmlException)
        {
            throw new MalformedResponseException(_data.Uid, ex.Message, ex);
        }
    }

    /// <summary>GET a URL, wrapping transport failures in <see cref="MetaSourceUnavailableException"/>.
    /// Real caller cancellation propagates unchanged; a timeout (TaskCanceledException while the
    /// token is not canceled) is treated as a source failure and wrapped.</summary>
    private async Task<string> GetStringOrThrowAsync(string url, CancellationToken ct)
    {
        try
        {
            return await _http.GetStringAsync(url, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException && ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or TaskCanceledException or IOException)
        {
            throw new MetaSourceUnavailableException(_data.Uid, $"Failed to fetch {url}", ex);
        }
    }

    // ── Knot shape (Fabric, Quilt) ──────────────────────────────────────────────

    private async Task<IReadOnlyList<MetaComponentRef>> GetKnotIndexAsync(CancellationToken ct)
    {
        var gameVersionsJson = await GetStringOrThrowAsync(_data.GameVersionsUrl!, ct).ConfigureAwait(false);
        var gameVersions = JsonSerializer.Deserialize<List<KnotGameVersionJson>>(gameVersionsJson, JsonOptions);

        if (gameVersions == null || gameVersions.Count == 0)
            return [];

        var results = new List<MetaComponentRef>();
        foreach (var gameVersion in gameVersions.Where(g => g.Stable && g.Version != null))
        {
            // A single game version failing (e.g. its loader list is temporarily unreachable)
            // must not fail the whole index — skip it and continue with the others.
            try
            {
                var loadersUrl = string.Format(CultureInfo.InvariantCulture, _data.LoadersUrlFormat!, gameVersion.Version);
                var loadersJson = await GetStringOrThrowAsync(loadersUrl, ct).ConfigureAwait(false);
                var loaderEntries = JsonSerializer.Deserialize<List<KnotLoaderListEntryJson>>(loadersJson, JsonOptions);

                if (loaderEntries == null) continue;

                foreach (var entry in loaderEntries)
                {
                    if (entry.Loader?.Version == null) continue;

                    results.Add(new MetaComponentRef
                    {
                        Uid = _data.Uid,
                        Version = GetProfileId(_data.ProfileIdPrefix!, entry.Loader.Version, gameVersion.Version!),
                        Name = string.Format(CultureInfo.InvariantCulture, _data.NameFormat, entry.Loader.Version),
                        Kind = _data.Kind,
                        ReleaseType = entry.Loader.Stable ? "release" : "beta",
                        Recommended = entry.Loader.Stable && IsRecommendedGame(gameVersion.Version!),
                    });
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (MetaSourceException)
            {
                // Skip this game version's loader list; try the next one.
            }
        }

        return results.AsReadOnly();
    }

    private async Task<MetaComponent?> GetKnotComponentAsync(string version, CancellationToken ct)
    {
        if (_data.ProfileIdPrefix == null
            || !TryParseProfileId(_data.ProfileIdPrefix, version, out var gameVersion, out var loaderVersion))
            return null;

        var profileUrl = string.Format(CultureInfo.InvariantCulture, _data.ProfileUrlFormat!, gameVersion!, loaderVersion!);
        var profileJson = await GetStringOrThrowAsync(profileUrl, ct).ConfigureAwait(false);
        var pistonVersion = JsonSerializer.Deserialize<PistonVersionJson>(profileJson, JsonOptions);
        if (pistonVersion == null) return null;

        return PistonComponentMapper.MapToComponent(
            pistonVersion,
            uid: _data.Uid,
            version: pistonVersion.Id ?? version,
            name: string.Format(CultureInfo.InvariantCulture, _data.NameFormat, loaderVersion),
            kind: _data.Kind,
            order: _data.Order);
    }

    /// <summary>Whether an index entry for this game version counts as recommended.</summary>
    private bool IsRecommendedGame(string gameVersion)
        => _data.Recommended == RecommendedRule.StableOnly
           || !gameVersion.Contains("pre", StringComparison.Ordinal);

    // ── Maven shape (Forge, NeoForge) ───────────────────────────────────────────

    private async Task<IReadOnlyList<MetaComponentRef>> GetMavenIndexAsync(CancellationToken ct)
    {
        var mavenXml = await GetStringOrThrowAsync(_data.MavenMetadataUrl!, ct).ConfigureAwait(false);
        var versions = MavenMetadataParser.ParseVersionsFromMetadata(mavenXml);

        if (versions.Count == 0)
            return [];

        return versions
            .Select(v => new MetaComponentRef
            {
                Uid = _data.Uid,
                Version = v,
                Name = string.Format(CultureInfo.InvariantCulture, _data.NameFormat, _data.DisplayVersion!(v)),
                Kind = _data.Kind,
                Recommended = false,
            })
            .ToList()
            .AsReadOnly();
    }

    /// <summary>
    /// Build a loader component out of the version JSON shipped inside the installer JAR
    /// (Forge, NeoForge).
    /// </summary>
    /// <remarks>
    /// The installer's <c>version.json</c> is already a complete Mojang-format profile: modern
    /// Forge declares <c>cpw.mods.bootstraplauncher.BootstrapLauncher</c> as its main class and
    /// carries its own <c>-p</c> module path, <c>-DignoreList</c> and <c>-DlibraryDirectory</c>
    /// arguments. It is therefore mapped verbatim — no ForgeWrapper indirection is injected here,
    /// unlike the meta-launcher path, whose curated profiles launch through ForgeWrapper and need
    /// <c>-Dforgewrapper.installer=${forge_installer_path}</c>. Adding those properties on this
    /// path would be wrong twice over: BootstrapLauncher never reads them, and no installer
    /// library is declared for the placeholder to resolve against, so it would survive into the
    /// command line literally.
    ///
    /// What this path does NOT do is run the installer's processors, so for Forge/NeoForge 1.13+
    /// the patched client JAR and the generated libraries the profile references are not produced.
    /// Those versions resolve and merge correctly but cannot launch from upstream metadata alone;
    /// the component therefore reports <c>RequiresInstallerProcessing</c>, and the launch pipeline
    /// refuses it unless the caller states the official installer already ran. Use the
    /// meta-launcher source (ForgeWrapper) for a fully autonomous launch.
    /// </remarks>
    private async Task<MetaComponent?> GetMavenComponentAsync(string version, CancellationToken ct)
    {
        var jarUrl = _data.InstallerJarUrl!(version);
        InstallerJarClient.Contents? contents;
        try
        {
            contents = await InstallerJarClient.GetContentsAsync(_http, jarUrl, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException && ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or TaskCanceledException or IOException)
        {
            throw new MetaSourceUnavailableException(_data.Uid, $"Failed to fetch installer JAR {jarUrl}", ex);
        }
        catch (JsonException ex)
        {
            throw new MalformedResponseException(_data.Uid, $"installer metadata is not valid JSON: {ex.Message}", ex);
        }

        // A Maven loader whose installer has no readable version.json is broken metadata,
        // not an absent version. Returning null here made the resolver report
        // ComponentNotFound and hid the real installer problem.
        if (contents?.Version == null)
            throw new MalformedResponseException(
                _data.Uid, $"installer {version} contains no readable version.json: {jarUrl}");

        var requiresProcessing = RequiresInstallerProcessing(version);
        InstallerProfile? installer = null;
        var installerLibraries = new List<LibraryEntry>();

        if (requiresProcessing)
        {
            if (contents.InstallProfile == null
                || contents.InstallProfile.Processors is not { Count: > 0 })
            {
                throw new MalformedResponseException(
                    _data.Uid,
                    $"installer {version} needs its processors but publishes no install_profile.json processors");
            }

            var installerJar = await CreateInstallerJarAsync(version, jarUrl, ct).ConfigureAwait(false);
            installerLibraries.Add(installerJar);
            installerLibraries.AddRange(PistonComponentMapper.MapLibraries(
                contents.InstallProfile.Libraries, sourceName: _data.Uid));
            installer = MapInstallerProfile(version, installerJar, contents.InstallProfile);
        }

        var component = PistonComponentMapper.MapToComponent(
            contents.Version,
            uid: _data.Uid,
            version: version,
            name: string.Format(CultureInfo.InvariantCulture, _data.NameFormat, _data.DisplayVersion!(version)),
            kind: _data.Kind,
            order: _data.Order,
            requiresInstallerProcessing: requiresProcessing);

        if (installer == null)
            return component;

        return component with
        {
            Fragment = component.Fragment! with
            {
                Installer = installer,
                InstallerLibraries = installerLibraries.AsReadOnly(),
            },
        };
    }

    /// <summary>Build the installer JAR entry, verified against the Maven-published SHA-1 sidecar.
    /// The installer is code the engine executes; downloading it unverified would undo the rest of
    /// the pipeline's integrity checks.</summary>
    private async Task<LibraryEntry> CreateInstallerJarAsync(
        string version, string jarUrl, CancellationToken ct)
    {
        var coordinate = _data.InstallerCoordinate?.Invoke(version)
            ?? throw new InvalidOperationException(
                $"Loader '{_data.Uid}' has no installer coordinate; it cannot run processors.");

        var sha1 = await GetInstallerJarSha1Async(version, ct).ConfigureAwait(false);
        return LibraryEntry.FromDirectUrl(coordinate, jarUrl, sha1);
    }

    private async Task<string> GetInstallerJarSha1Async(string version, CancellationToken ct)
    {
        var sha1Url = _data.InstallerJarSha1Url?.Invoke(version)
            ?? throw new InvalidOperationException(
                $"Loader '{_data.Uid}' has no installer SHA-1 URL; refusing to execute an unverified installer.");

        var text = await GetStringOrThrowAsync(sha1Url, ct).ConfigureAwait(false);

        // Maven sidecars are either a bare digest or "<digest>  <filename>".
        var token = text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (token is not { Length: 40 } || !token.All(char.IsAsciiHexDigit))
        {
            throw new MalformedResponseException(
                _data.Uid, $"installer SHA-1 sidecar is malformed: {sha1Url}");
        }

        return token.ToLowerInvariant();
    }

    private InstallerProfile MapInstallerProfile(
        string version, LibraryEntry installerJar, InstallProfileJson installProfile)
    {
        var data = new Dictionary<string, InstallerDataValue>(StringComparer.Ordinal);
        if (installProfile.Data != null)
        {
            foreach (var (key, value) in installProfile.Data)
            {
                switch (value.ValueKind)
                {
                    case JsonValueKind.Object:
                        data[key] = new InstallerDataValue
                        {
                            Client = ReadString(value, "client"),
                            Server = ReadString(value, "server"),
                        };
                        break;
                    case JsonValueKind.String:
                        var text = value.GetString();
                        data[key] = new InstallerDataValue { Client = text, Server = text };
                        break;
                }
            }
        }

        var processors = new List<InstallerProcessor>();
        foreach (var processor in installProfile.Processors ?? [])
        {
            if (string.IsNullOrWhiteSpace(processor.Jar))
            {
                throw new MalformedResponseException(
                    _data.Uid, "an installer processor published no JAR coordinate");
            }

            processors.Add(new InstallerProcessor
            {
                Sides = processor.Sides?.AsReadOnly() ?? [],
                Jar = processor.Jar,
                Classpath = processor.Classpath?.AsReadOnly() ?? [],
                Arguments = processor.Args?.AsReadOnly() ?? [],
                Outputs = processor.Outputs is { Count: > 0 } outputs
                    ? new Dictionary<string, string>(outputs, StringComparer.Ordinal)
                    : new Dictionary<string, string>(StringComparer.Ordinal),
            });
        }

        return new InstallerProfile
        {
            Id = $"{_data.Uid}:{version}",
            Version = installProfile.Version ?? version,
            MinecraftVersion = installProfile.Minecraft,
            InstallerJar = installerJar,
            Data = data.AsReadOnly(),
            Processors = processors.AsReadOnly(),
        };
    }

    private static string? ReadString(JsonElement value, string property) =>
        value.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;

    /// <summary>Whether this maven-shape loader version needs its official installer's processors.
    /// Forge 1.13+ and every NeoForge release do; Forge up to 1.12.2 ships a complete
    /// LaunchWrapper profile and needs only its libraries downloaded. A custom maven-shape loader
    /// is treated as needing processing, because guessing "no" would launch a half-installed game.</summary>
    internal bool RequiresInstallerProcessing(string version)
    {
        if (!_data.IsMavenShape)
            return false;

        if (_data.Uid == WellKnownUids.NeoForge)
            return true;

        if (_data.Uid != WellKnownUids.Forge)
            return true;

        // Forge versions are "{minecraftVersion}-{forgeVersion}" (e.g. "1.20.1-47.4.10").
        var hyphen = version.LastIndexOf('-');
        if (hyphen <= 0)
            return true;

        var parts = version[..hyphen].Split('.');
        if (parts.Length < 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            return true;
        }

        return major > 1 || major == 1 && minor >= 13;
    }

    // ── Composite profile id (knot shape) ───────────────────────────────────────

    /// <summary>Construct the profile id from its parts (e.g. "fabric-loader-0.15.11-1.20.4").</summary>
    internal static string GetProfileId(string prefix, string loaderVersion, string gameVersion)
        => $"{prefix}{loaderVersion}-{gameVersion}";

    /// <summary>Parse a composite profile id back into game and loader versions.
    /// The loader version is split from the game version at the LAST hyphen.</summary>
    internal static bool TryParseProfileId(
        string prefix, string profileId, out string? gameVersion, out string? loaderVersion)
    {
        gameVersion = null;
        loaderVersion = null;

        if (!profileId.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        var remainder = profileId[prefix.Length..];

        // A game version may itself contain hyphens ("1.20.4-pre1"), and so may a loader version.
        // Walk from the right and take the first split whose game-version side starts like a
        // Minecraft version; splitting at the last hyphen alone produces game "pre1".
        for (var hyphen = remainder.Length - 1; hyphen > 0; hyphen--)
        {
            if (remainder[hyphen] != '-') continue;

            var candidateGame = remainder[(hyphen + 1)..];
            if (!LooksLikeGameVersion(candidateGame)) continue;

            gameVersion = candidateGame;
            loaderVersion = remainder[..hyphen];
            return loaderVersion.Length > 0;
        }

        return false;
    }

    private static bool LooksLikeGameVersion(string value)
    {
        if (value.Length == 0)
            return false;
        if (char.IsAsciiDigit(value[0]))
        {
            // A bare revision ("1" from "26.4-snapshot-1") is not a game version; every real
            // Minecraft version carries a dot or a legacy snapshot's week marker.
            return value.Contains('.', StringComparison.Ordinal)
                || value.Contains('w', StringComparison.Ordinal);
        }
        return value[0] is 'a' or 'b' or 'c'
            && value.Length > 1
            && char.IsAsciiDigit(value[1]);
    }
}
