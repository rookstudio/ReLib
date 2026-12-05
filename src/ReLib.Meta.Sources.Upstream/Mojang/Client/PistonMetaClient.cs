namespace ReLib.Meta.Sources.Upstream.Mojang.Client;

using ReLib.Meta.Sources.Upstream.Mojang;

/// <summary>HTTP client for the Mojang piston-meta endpoints.</summary>
public sealed class PistonMetaClient : IPistonMetaClient
{
    private readonly HttpClient _http;

    /// <param name="http">HttpClient used for all piston-meta requests.</param>
    public PistonMetaClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    /// <summary>Fetch the version manifest JSON.</summary>
    public async Task<string> GetManifestAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(MojangEndpoints.PistonMetaManifestUrl, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Fetch a per-version JSON by absolute URL.</summary>
    /// <param name="url">Absolute URL from a manifest entry.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<string> GetVersionAsync(string url, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }
}
