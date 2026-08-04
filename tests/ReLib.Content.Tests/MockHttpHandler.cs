using System.Net;

namespace ReLib.Content.Tests;

/// <summary>Serves configured byte content for specific URLs, for testing the cache and installer.</summary>
internal sealed class MockHttpHandler : HttpMessageHandler
{
    private readonly Dictionary<string, byte[]> _responses = new();
    private readonly Dictionary<string, Exception> _errors = new();

    public void Return(string url, byte[] content) => _responses[url] = content;
    public void ThrowOn(string url, Exception error) => _errors[url] = error;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = request.RequestUri!.ToString();
        if (_errors.TryGetValue(key, out var error))
            throw error;

        if (!_responses.TryGetValue(key, out var bytes))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(bytes),
        };
        return Task.FromResult(response);
    }
}
