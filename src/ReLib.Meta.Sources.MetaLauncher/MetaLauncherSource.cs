using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Sources.MetaLauncher.Client;
using ReLib.Meta.Sources.MetaLauncher.Json;
using ReLib.Meta.Sources.MetaLauncher.Mapping;

namespace ReLib.Meta.Sources.MetaLauncher;

/// <summary>IMetaSource implementation for PrismLauncher meta-repository.</summary>
public sealed class MetaLauncherSource : IMetaSource
{
    private readonly string _baseUrl;

    private readonly IMetaLauncherHttpClient _httpClient;

    private readonly MavenSidecarResolver _sidecar;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly ConcurrentDictionary<string, IReadOnlyList<MetaComponentRef>?> _indexCache = new();

    private IReadOnlyList<string>? _globalUids;

    /// <param name="httpClient">HTTP client for meta-launcher meta JSON files.</param>
    /// <param name="baseUrl">Base URL of the meta repository; defaults to PrismLauncher's own
    /// <c>https://meta.prismlauncher.org/v1</c>. Forks are opt-in through this parameter. The Ely.by
    /// fork that used to be the default adds only <c>by.ely.authlib</c> and
    /// <c>moe.yushi.authlibinjector</c> to an otherwise identical index, and neither uid is of any
    /// use unless the launcher wires Ely.by in itself — so the default points at upstream, which is
    /// the endpoint the PrismLauncher project actually operates.</param>
    public MetaLauncherSource(IMetaLauncherHttpClient httpClient, string? baseUrl = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _sidecar = new MavenSidecarResolver(_httpClient);
        _baseUrl = baseUrl ?? "https://meta.prismlauncher.org/v1";
    }

    /// <summary>Gets the index: the repository exposes a real global index ({base}/index.json)
    /// naming every package uid it hosts. Discover the uids from it, then merge each uid's
    /// per-uid version index (cached per uid). A uid listed globally but absent per-uid is skipped.</summary>
    public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        var uids = _globalUids;
        if (uids == null)
        {
            var json = await _httpClient.GetStringAsync($"{_baseUrl}/index.json", ct).ConfigureAwait(false);

            try
            {
                using var doc = JsonDocument.Parse(json);
                var packages = doc.RootElement.GetProperty("packages");
                var list = new List<string>(packages.GetArrayLength());
                foreach (var package in packages.EnumerateArray())
                {
                    var uid = package.GetProperty("uid").GetString();
                    if (!string.IsNullOrEmpty(uid))
                        list.Add(uid);
                }

                uids = list.AsReadOnly();
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                throw new MalformedResponseException("meta-launcher", ex.Message, ex);
            }
            _globalUids = uids;
        }

        var index = new List<MetaComponentRef>();
        foreach (var uid in uids)
        {
            ct.ThrowIfCancellationRequested();

            var uidIndex = await GetOrFetchUidIndexAsync(uid, ct).ConfigureAwait(false);
            if (uidIndex != null)
                index.AddRange(uidIndex);
        }

        return index.AsReadOnly();
    }

    /// <summary>Fetches and maps a component from meta-launcher meta-repository.</summary>
    public async Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
    {
        var url = $"{_baseUrl}/{uid}/{version}.json";
        try
        {
            var json = await _httpClient.GetStringAsync(url, ct).ConfigureAwait(false);
            var versionJson = JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions);
            if (versionJson == null) return null;

            var component = MetaLauncherComponentMapper.MapToComponent(versionJson);

            // A loader lists its libraries as bare Maven coordinates with no digest (Fabric does
            // this for ASM, mixin, the loader and the intermediary). Read each one's .sha1 sidecar
            // and size now, while the source is on the network, so the resolved component carries a
            // verifiable promise for every library and the install plan stays a pure function of
            // verified metadata.
            return await _sidecar.EnrichAsync(component, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // A pruned or unpublished version is "not present", not a transport failure. The
            // resolver relies on null to skip an optional branch; wrapping it made a missing
            // dependency abort the whole resolve.
            return null;
        }
        catch (HttpRequestException ex)
        {
            throw new MetaSourceUnavailableException(uid, ex.Message, ex);
        }
        catch (JsonException ex)
        {
            throw new MalformedResponseException(uid, ex.Message, ex);
        }
    }

    private async Task<IReadOnlyList<MetaComponentRef>?> GetOrFetchUidIndexAsync(string uid, CancellationToken ct)
    {
        if (_indexCache.TryGetValue(uid, out var cached))
            return cached;

        string json;
        try
        {
            json = await _httpClient.GetStringAsync($"{_baseUrl}/{uid}/index.json", ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            _indexCache[uid] = null; // Uid not in this repository — nothing indexed for it
            return null;
        }

        List<MetaComponentRef> list;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var versions = doc.RootElement.GetProperty("versions");
            list = new List<MetaComponentRef>(versions.GetArrayLength());

            foreach (var entry in versions.EnumerateArray())
            {
                var versionStr = entry.GetProperty("version").GetString()!;
                var type = entry.TryGetProperty("type", out var typeEl)
                    ? typeEl.GetString() ?? "release"
                    : "release";
                var releaseTime = entry.TryGetProperty("releaseTime", out var timeEl)
                    ? timeEl.GetString()
                    : null;
                var recommended = entry.TryGetProperty("recommended", out var recEl)
                    && recEl.GetBoolean();

                // Loader index entries carry their target Minecraft version in the net.minecraft
                // requirement (e.g. Forge 61.1.14 -> equals "1.21.11"). Surface it so consumers can
                // filter loader versions by Minecraft version without fetching every component.
                string? mcVersion = null;
                string? mcVersionRange = null;
                if (entry.TryGetProperty("requires", out var reqs) && reqs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var req in reqs.EnumerateArray())
                    {
                        var reqUid = req.TryGetProperty("uid", out var uidEl)
                            ? uidEl.GetString()
                            : null;
                        if (reqUid != null && reqUid != WellKnownUids.Minecraft)
                            continue;

                        if (req.TryGetProperty("equals", out var eqEl) && eqEl.GetString() is { } eq)
                            mcVersion = eq;
                        else if (req.TryGetProperty("suggests", out var suEl) && suEl.GetString() is { } su)
                            mcVersion = su;

                        if (req.TryGetProperty("compatible", out var coEl) && coEl.GetString() is { } co)
                            mcVersionRange = co;

                        break;
                    }
                }

                list.Add(new MetaComponentRef
                {
                    Uid = uid,
                    Version = versionStr,
                    Name = $"{uid} {versionStr}",
                    Kind = MetaLauncherComponentMapper.DetermineKind(uid),
                    ReleaseType = type,
                    ReleaseTime = releaseTime,
                    Recommended = recommended,
                    McVersion = mcVersion,
                    McVersionRange = mcVersionRange,
                });
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new MalformedResponseException(uid, ex.Message, ex);
        }

        _indexCache[uid] = list;
        return list;
    }
}
