using System.Net.Http;

namespace ReLib.Meta.Sources.MetaLauncher.Client;

/// <summary>HTTP client for meta-launcher meta-launcher raw JSON files.</summary>
public sealed class MetaLauncherHttpClient : IMetaLauncherHttpClient
{
    private readonly HttpClient _http;

    /// <param name="http">HttpClient used for all meta-launcher meta requests.</param>
    public MetaLauncherHttpClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    /// <summary>GET a raw JSON resource by absolute URL.</summary>
    /// <param name="url">Absolute URL of the meta JSON file.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<string> GetStringAsync(string url, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// <summary>GET a small sidecar, returning its trimmed body or <c>null</c> when it is absent.
    /// A missing sidecar (any non-success status) is an ordinary answer, not a failure.</summary>
    public async Task<string?> TryGetStringAsync(string url, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return body.Trim();
    }

    /// <summary>HEAD a URL and return its reported <c>Content-Length</c>, or <c>null</c> when the
    /// server does not report one or the resource is absent.</summary>
    public async Task<long?> TryGetContentLengthAsync(string url, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, url);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? response.Content.Headers.ContentLength : null;
    }

    /// <summary>GET an artifact and return the SHA-1 of its bytes and their count, streaming the
    /// body through the hash so a large jar is never held whole in memory. Returns <c>null</c> when
    /// the artifact is absent (any non-success status).</summary>
    public async Task<(string Sha1, long Size)?> TryHashContentAsync(
        string url, CancellationToken ct = default)
    {
        using var response = await _http
            .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            return null;

        using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var sha1 = System.Security.Cryptography.SHA1.Create();
        var buffer = new byte[1 << 16];
        long size = 0;
        int read;
        while ((read = await body.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            sha1.TransformBlock(buffer, 0, read, null, 0);
            size += read;
        }
        sha1.TransformFinalBlock(buffer, 0, 0);
        return (Convert.ToHexStringLower(sha1.Hash!), size);
    }
}
