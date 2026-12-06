using System.Net;
using System.Text;
using FluentAssertions;
using ReLib.Meta.Sources.Upstream.Mojang;
using ReLib.Meta.Sources.Upstream.Mojang.Client;

namespace ReLib.Meta.Sources.Upstream.Tests;

/// <summary>The transport half of the Mojang source: exact bytes for digest verification, a bound
/// before any document is parsed, and the caller's URL policy applied before a request leaves.</summary>
public sealed class PistonMetaClientTests
{
    [Fact]
    public async Task VersionBytes_AreTheExactPublishedBytes()
    {
        var published = Encoding.UTF8.GetBytes("""{ "id": "1.20.1" }""");
        var client = Client(_ => Content(published));

        var bytes = await client.GetVersionBytesAsync("https://piston-meta.mojang.com/v.json");

        bytes.Should().Equal(published);
    }

    [Fact]
    public async Task OversizedMetadata_IsRefusedBeforeParsing()
    {
        var oversized = new byte[MojangUpstreamSource.MaxMetadataBytes + 1];
        var client = Client(_ => Content(oversized));

        var act = () => client.GetManifestAsync();

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*metadata ceiling*");
    }

    [Fact]
    public async Task DeclaredUrlPolicy_IsAppliedBeforeTheRequest()
    {
        Uri? requested = null;
        var client = Client(request =>
        {
            requested = request.RequestUri;
            return Content(Encoding.UTF8.GetBytes("{}"));
        }, url => url.Replace(
            "piston-meta.mojang.com", "mirror.example", StringComparison.Ordinal));

        await client.GetManifestAsync();

        requested.Should().NotBeNull();
        requested!.Host.Should().Be("mirror.example");
    }

    [Fact]
    public async Task NonSuccessStatus_IsThrownAsARequestFailure()
    {
        var client = Client(_ => new HttpResponseMessage(HttpStatusCode.NotFound));

        var act = () => client.GetManifestAsync();

        await act.Should().ThrowAsync<HttpRequestException>()
            .WithMessage("*404*");
    }

    private static PistonMetaClient Client(
        Func<HttpRequestMessage, HttpResponseMessage> respond,
        Func<string, string>? declareUrl = null)
        => new(new HttpClient(new Handler(respond)), declareUrl);

    private static HttpResponseMessage Content(byte[] bytes)
        => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(respond(request));
    }
}
