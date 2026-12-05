namespace ReLib.Meta.Sources.Upstream.LiteLoader.Client;

/// <summary>HTTP client for the LiteLoader versions manifest.</summary>
public sealed class LiteLoaderClient : ILiteLoaderClient
{
    private readonly HttpClient _http;
    private readonly string _manifestUrl;

    /// <param name="http">HttpClient used for the manifest request.</param>
    /// <param name="manifestUrl">Override manifest URL; defaults to the standard endpoint.</param>
    public LiteLoaderClient(HttpClient http, string? manifestUrl = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _manifestUrl = manifestUrl ?? LiteLoaderEndpoints.DefaultManifestUrl;
    }

    /// <summary>Fetch the LiteLoader versions manifest JSON.</summary>
    public async Task<string> GetManifestAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(_manifestUrl, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }
}
