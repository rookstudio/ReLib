using System.Net;
using System.Text;

namespace ReLib.Mods.Providers.Modrinth.Tests;

/// <summary>Fake HTTP handler that returns canned JSON responses for testing.
/// Matches exact paths first (with leading /), then falls back to suffix match
/// for paths registered without a leading slash.</summary>
internal sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly Dictionary<string, (int Status, string Body)> _responses = new();

    public void When(Uri url, int status, string jsonBody)
    {
        _responses[url.AbsolutePath] = (status, jsonBody);
    }

    /// <summary>User-Agent observed on the most recent request.</summary>
    public string? LastUserAgent { get; private set; }

    public void WhenPath(string pathSuffix, int status, string jsonBody)
    {
        _responses[pathSuffix] = (status, jsonBody);
    }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastUserAgent = request.Headers.UserAgent.ToString();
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
