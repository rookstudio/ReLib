using System.Text;
using ReLib.Meta.Sources.Upstream.Mojang;

namespace ReLib.Meta.Sources.Upstream.Mojang.Client;

/// <summary>HTTP client for the Mojang piston-meta endpoints. Every response is bounded before it
/// is parsed, because a metadata document is the input a whole plan is derived from and an
/// unbounded read is a remote out-of-memory switch. A caller can supply a URL policy (for example
/// the launcher's declared-host check) so the source cannot quietly widen its reach.</summary>
public sealed class PistonMetaClient : IPistonMetaClient
{
    private readonly HttpClient _http;
    private readonly Func<string, string>? _declareUrl;

    /// <param name="http">HttpClient used for all piston-meta requests.</param>
    /// <param name="declareUrl">Optional policy applied to every URL before it is requested; it
    /// may throw to refuse a host, exactly as a declared-source check does.</param>
    public PistonMetaClient(HttpClient http, Func<string, string>? declareUrl = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _declareUrl = declareUrl;
    }

    /// <summary>Fetch the version manifest JSON.</summary>
    public async Task<string> GetManifestAsync(CancellationToken ct = default)
        => Encoding.UTF8.GetString(
            await GetBytesAsync(MojangEndpoints.PistonMetaManifestUrl, ct).ConfigureAwait(false));

    /// <summary>Fetch a per-version JSON by absolute URL.</summary>
    /// <param name="url">Absolute URL from a manifest entry.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<string> GetVersionAsync(string url, CancellationToken ct = default)
        => Encoding.UTF8.GetString(await GetBytesAsync(url, ct).ConfigureAwait(false));

    /// <summary>Fetch a per-version JSON as the exact bytes the publisher served.</summary>
    /// <param name="url">Absolute URL from a manifest entry.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task<byte[]> GetVersionBytesAsync(string url, CancellationToken ct = default)
        => GetBytesAsync(url, ct);

    private async Task<byte[]> GetBytesAsync(string url, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        var target = _declareUrl is null ? url : _declareUrl(url);
        using var response = await _http
            .GetAsync(target, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > MojangUpstreamSource.MaxMetadataBytes)
            throw new InvalidDataException(
                $"{url} announced more than the {MojangUpstreamSource.MaxMetadataBytes}-byte metadata ceiling");

        using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long copied = 0;
        while (true)
        {
            var wanted = (int)Math.Min(
                chunk.Length, MojangUpstreamSource.MaxMetadataBytes + 1 - copied);
            var read = await body.ReadAsync(chunk.AsMemory(0, wanted), ct).ConfigureAwait(false);
            if (read == 0)
                return buffer.ToArray();

            copied += read;
            if (copied > MojangUpstreamSource.MaxMetadataBytes)
                throw new InvalidDataException(
                    $"{url} exceeded the {MojangUpstreamSource.MaxMetadataBytes}-byte metadata ceiling");

            await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
        }
    }
}
