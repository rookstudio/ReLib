using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Sources.Upstream.Mojang.Client;
using ReLib.Meta.Sources.Upstream.Mojang.Json;
using ReLib.Meta.Sources.Upstream.Shared;

namespace ReLib.Meta.Sources.Upstream.Mojang;

/// <summary>IMetaSource implementation for Mojang's piston-meta (vanilla only).
///
/// <para>Every byte a plan is derived from is bounded and, when the manifest publishes one, checked
/// against its SHA-1 before it is parsed. Mapping is strict for the same reason: a version with no
/// entry point, a library with no coordinate, or a rule with no action is refused next to the
/// missing field instead of becoming a profile that fails much later at launch.</para></summary>
public sealed class MojangUpstreamSource : IMetaSource
{
    /// <summary>The version manifest listing every version Mojang publishes.</summary>
    public const string ManifestUrl = MojangEndpoints.PistonMetaManifestUrl;

    /// <summary>The metadata ceiling applied before anything is parsed. Mojang publishes digests but
    /// no byte sizes for its metadata documents, so a policy ceiling is the only bound available
    /// before reading untrusted JSON into memory.</summary>
    public const long MaxMetadataBytes = 16L * 1024 * 1024;

    private const string SourceName = "mojang";

    private readonly IPistonMetaClient _client;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    // The version manifest is large and changes rarely; cache it per source instance so resolving
    // several components does not re-download it for every lookup (the CachingMetaSource disk cache
    // only helps across instances). It is still refreshed periodically so a long-lived instance
    // notices newly released versions.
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

    private async Task<PistonManifestJson> GetManifestCachedAsync(CancellationToken ct)
    {
        var cached = _manifest;
        if (cached != null && DateTime.UtcNow - cached.FetchedAtUtc < ManifestCacheTtl)
            return cached.Json;

        var manifestJson = await FetchManifestAsync(ct).ConfigureAwait(false);
        if (Encoding.UTF8.GetByteCount(manifestJson) > MaxMetadataBytes)
            throw new MalformedResponseException(
                SourceName, $"{ManifestUrl} exceeded the {MaxMetadataBytes}-byte metadata ceiling");

        PistonManifestJson? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<PistonManifestJson>(manifestJson, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new MalformedResponseException(
                SourceName, $"{ManifestUrl} is not the shape expected", ex);
        }

        if (parsed == null)
            throw new MalformedResponseException(SourceName, $"{ManifestUrl} was the JSON null");

        _manifest = new ManifestSnapshot(parsed, DateTime.UtcNow);
        return parsed;
    }

    private async Task<string> FetchManifestAsync(CancellationToken ct)
    {
        try
        {
            return await _client.GetManifestAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            throw new MetaSourceUnavailableException(
                WellKnownUids.Minecraft, $"{ManifestUrl} timed out", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new MetaSourceUnavailableException(
                WellKnownUids.Minecraft, $"{ManifestUrl} answered: {ex.Message}", ex);
        }
        catch (InvalidDataException ex)
        {
            throw new MalformedResponseException(SourceName, ex.Message, ex);
        }
        catch (IOException ex)
        {
            throw new MetaSourceUnavailableException(
                WellKnownUids.Minecraft, $"{ManifestUrl} could not be read: {ex.Message}", ex);
        }
    }

    private async Task<byte[]> FetchVersionBytesAsync(string url, CancellationToken ct)
    {
        try
        {
            return await _client.GetVersionBytesAsync(url, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            throw new MetaSourceUnavailableException(
                WellKnownUids.Minecraft, $"{url} timed out", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new MetaSourceUnavailableException(
                WellKnownUids.Minecraft, $"{url} answered: {ex.Message}", ex);
        }
        catch (InvalidDataException ex)
        {
            throw new MalformedResponseException(SourceName, ex.Message, ex);
        }
        catch (IOException ex)
        {
            throw new MetaSourceUnavailableException(
                WellKnownUids.Minecraft, $"{url} could not be read: {ex.Message}", ex);
        }
    }

    /// <summary>List all vanilla versions from the Mojang manifest. A version is recommended when
    /// Mojang's own channel says it is a release; a snapshot is offered, never recommended.</summary>
    public async Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
    {
        var manifest = await GetManifestCachedAsync(ct).ConfigureAwait(false);
        var entries = (manifest.Versions ?? [])
            .Where(v => !string.IsNullOrWhiteSpace(v.Id))
            .Select(v => new MetaComponentRef
            {
                Uid = WellKnownUids.Minecraft,
                Version = v.Id!,
                Name = "Minecraft",
                Kind = ComponentKind.Game,
                ReleaseType = v.Type,
                ReleaseTime = v.ReleaseTime,
                McVersion = v.Id,
                Recommended = string.Equals(v.Type, "release", StringComparison.Ordinal),
            })
            .ToList();

        return entries.Count > 0
            ? entries.AsReadOnly()
            : throw new MalformedResponseException(
                SourceName, $"{ManifestUrl} listed no version this source could address");
    }

    /// <summary>Fetch a vanilla version component; returns null for any non-vanilla uid.</summary>
    public async Task<MetaComponent?> GetComponentAsync(
        string uid, string version, CancellationToken ct = default)
    {
        if (!string.Equals(uid, WellKnownUids.Minecraft, StringComparison.Ordinal))
            return null;

        var manifest = await GetManifestCachedAsync(ct).ConfigureAwait(false);
        var entry = manifest.Versions?
            .FirstOrDefault(v => string.Equals(v.Id, version, StringComparison.Ordinal));
        if (entry?.Url == null)
            return null;

        var bytes = await FetchVersionBytesAsync(entry.Url, ct).ConfigureAwait(false);
        if (bytes.Length > MaxMetadataBytes)
            throw new MalformedResponseException(
                SourceName, $"{entry.Url} exceeded the {MaxMetadataBytes}-byte metadata ceiling");

        if (entry.Sha1 is not null)
        {
            var actual = Convert.ToHexStringLower(SHA1.HashData(bytes));
            if (!string.Equals(actual, entry.Sha1, StringComparison.OrdinalIgnoreCase))
                throw new MalformedResponseException(
                    SourceName,
                    $"{entry.Url} hashed to {actual} while the manifest published {entry.Sha1}");
        }

        PistonVersionJson? piston;
        try
        {
            piston = JsonSerializer.Deserialize<PistonVersionJson>(bytes, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new MalformedResponseException(
                SourceName, $"{entry.Url} is not the shape expected", ex);
        }

        if (piston == null)
            throw new MalformedResponseException(
                SourceName, $"{entry.Url} was the JSON null");

        var component = PistonComponentMapper.MapToComponent(
            piston,
            uid: WellKnownUids.Minecraft,
            version: piston.Id ?? version,
            name: "Minecraft",
            kind: ComponentKind.Game,
            order: -2,
            sourceName: SourceName);

        // Take from the manifest entry only what the version JSON itself leaves out.
        return component with
        {
            ReleaseTime = piston.ReleaseTime ?? entry.ReleaseTime,
            ReleaseType = piston.Type ?? entry.Type,
        };
    }
}
