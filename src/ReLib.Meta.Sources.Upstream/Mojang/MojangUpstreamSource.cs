using System.Text.Json;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Sources.Upstream.Mojang.Client;
using ReLib.Meta.Sources.Upstream.Mojang.Json;
using ReLib.Meta.Sources.Upstream.Shared;

namespace ReLib.Meta.Sources.Upstream.Mojang;

/// <summary>IMetaSource implementation for Mojang's piston-meta (vanilla only).</summary>
public sealed class MojangUpstreamSource : IMetaSource
{
    private readonly IPistonMetaClient _client;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    // The version manifest (version_manifest_v2.json) is large and changes rarely; cache it
    // per source instance so resolving several components does not re-download it for every
    // lookup (the CachingMetaSource disk cache only helps across instances). It is still
    // refreshed periodically so a long-lived instance notices newly released versions.
    private static readonly TimeSpan ManifestCacheTtl = TimeSpan.FromMinutes(30);

    // Manifest and its fetch time live in one immutable snapshot behind one volatile reference,
    // so a reader always sees a manifest together with its own timestamp — never one paired with
    // the other snapshot's. That leaves nothing to lock and therefore nothing to dispose, which
    // matters because IMetaSource implementations are handed to CompositeMetaSource and never
    // disposed by it. Two callers racing on a cold cache may both fetch; the fetch is idempotent
    // and the loser's snapshot is simply overwritten.
    private sealed record ManifestSnapshot(PistonManifestJson Json, DateTime FetchedAtUtc);
    private volatile ManifestSnapshot? _manifest;

    /// <param name="client">Piston-meta HTTP client.</param>
    public MojangUpstreamSource(IPistonMetaClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    private async Task<PistonManifestJson?> GetManifestCachedAsync(CancellationToken ct)
    {
        var cached = _manifest;
        if (cached != null && DateTime.UtcNow - cached.FetchedAtUtc < ManifestCacheTtl)
            return cached.Json;

        var manifestJson = await _client.GetManifestAsync(ct).ConfigureAwait(false);
        var parsed = JsonSerializer.Deserialize<PistonManifestJson>(manifestJson, JsonOptions);

        // A manifest that failed to parse is not cached: the next call retries instead of
        // serving the failure for the whole TTL.
        if (parsed != null)
            _manifest = new ManifestSnapshot(parsed, DateTime.UtcNow);

        return parsed;
    }

    /// <summary>List all vanilla versions from the Mojang manifest.</summary>
    public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        var manifest = await GetManifestCachedAsync(ct).ConfigureAwait(false);

        if (manifest?.Versions == null || manifest.Versions.Count == 0)
            return [];

        return manifest.Versions.Select(v => new MetaComponentRef
        {
            Uid = WellKnownUids.Minecraft,
            Version = v.Id ?? "",
            Name = "Minecraft",
            ReleaseType = v.Type,
            ReleaseTime = v.ReleaseTime,
            Recommended = v.Id == manifest.Latest?.Release,
        }).ToList().AsReadOnly();
    }

    /// <summary>Fetch a vanilla version component; returns null for any non-vanilla uid.</summary>
    public async Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
    {
        if (uid != WellKnownUids.Minecraft)
            return null;

        // Fetch manifest to find version URL
        var manifest = await GetManifestCachedAsync(ct).ConfigureAwait(false);

        var entry = manifest?.Versions?.FirstOrDefault(v => v.Id == version);
        if (entry?.Url == null) return null;

        // Fetch version JSON
        var versionJson = await _client.GetVersionAsync(entry.Url, ct).ConfigureAwait(false);
        var pistonVersion = JsonSerializer.Deserialize<PistonVersionJson>(versionJson, JsonOptions);
        if (pistonVersion == null) return null;

        // Map to MetaComponent using the shared mapper
        return PistonComponentMapper.MapToComponent(
            pistonVersion,
            uid: WellKnownUids.Minecraft,
            version: pistonVersion.Id ?? version,
            name: "Minecraft",
            kind: ComponentKind.Game,
            order: -2);
    }
}
