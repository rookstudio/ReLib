using System.Net;
using System.Text;

namespace ReLib.Mods.Providers.CurseForge.Tests;

/// <summary>Fake HTTP handler that returns canned JSON responses for testing.
/// Matches exact paths first (with leading /), then falls back to suffix match
/// for paths registered without a leading slash.</summary>
internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Dictionary<string, (int Status, string Body)> _responses = new();
    private readonly List<Uri> _requests = [];
    private readonly List<string?> _apiKeys = [];

    /// <summary>Every URI this handler was asked for, in order. Lets a test assert that a
    /// code path made no request at all (e.g. never reached for a mod artifact).</summary>
    public IReadOnlyList<Uri> Requests => _requests;

    /// <summary>The <c>X-Api-Key</c> value each request carried, in order; null when it carried
    /// none. A credential must never ride a CDN download.</summary>
    public IReadOnlyList<string?> ApiKeys => _apiKeys;

    public void When(Uri url, int status, string jsonBody)
    {
        _responses[url.AbsolutePath] = (status, jsonBody);
    }

    public void WhenPath(string pathSuffix, int status, string jsonBody)
    {
        _responses[pathSuffix] = (status, jsonBody);
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri != null)
            _requests.Add(request.RequestUri);
        _apiKeys.Add(request.Headers.TryGetValues("X-Api-Key", out var keys)
            ? keys.FirstOrDefault()
            : null);

        var path = request.RequestUri?.AbsolutePath ?? "";

        // Exact match first (path starts with /)
        if (_responses.TryGetValue(path, out var match))
        {
            return Ok(match, request);
        }

        // Suffix fallback (for paths registered without leading /)
        var suffixMatch = _responses.FirstOrDefault(kv =>
            !kv.Key.StartsWith('/') && path.EndsWith(kv.Key, StringComparison.Ordinal));
        if (suffixMatch.Key != null)
        {
            return Ok(suffixMatch.Value, request);
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent($"{{\"error\":\"no mock for {path}\"}}", Encoding.UTF8, "application/json"),
            RequestMessage = request,
        });
    }

    private static Task<HttpResponseMessage> Ok(
        (int Status, string Body) response, HttpRequestMessage request)
    {
        return Task.FromResult(new HttpResponseMessage((HttpStatusCode)response.Status)
        {
            Content = new StringContent(response.Body, Encoding.UTF8, "application/json"),
            RequestMessage = request,
        });
    }
}
