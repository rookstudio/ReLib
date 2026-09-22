using System.Net;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using ReLib.Engine.Installer;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.TestKit.Builders;

namespace ReLib.Engine.Tests;

public class GameFileExtractorAssetsTests
{
    private const string IndexJson = """
        {"objects": {
          "icons/icon_16x16.png": {"hash": "5ff04807c356f1beed0b86ccf659b44b9983e3fa", "size": 781},
          "icons/icon_128x128.png": {"hash": "b62ca8ec10d07e6bf5ac8dae0c8c1d2e6a1e3356", "size": 9101}
        }}
        """;

    [Fact]
    public async Task ExtractAsync_FreshInstall_EmitsEntriesForEachAssetObject()
    {
        using var tmp = new TempDir();
        var assetsDir = Path.Combine(tmp.Path, "assets");
        var indexUrl = "https://example.com/indexes/test.json";
        var sha1 = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(IndexJson))).ToLowerInvariant();

        var handler = new MockHttpHandler();
        handler.SetResponse(indexUrl, IndexJson);

        var profile = new LaunchProfileBuilder()
            .WithAssetEntry(new AssetEntry
            {
                Id = "test",
                Sha1 = sha1,
                Size = IndexJson.Length,
                TotalSize = 9882,
                Url = indexUrl,
            })
            .Build();

        var extractor = new GameFileExtractor();
        var paths = new PathsConfig { AssetsDirectory = assetsDir };

        var entries = await extractor.ExtractAsync(
            profile, "1.20.4", paths, javaInfo: null, new HttpClient(handler), CancellationToken.None);

        // Index JSON must land on disk so the game can read it at launch.
        File.Exists(Path.Combine(assetsDir, "indexes", "test.json")).Should().BeTrue();

        var objects = entries
            .Where(e => e.Name.StartsWith("asset/", StringComparison.Ordinal))
            .ToList();

        objects.Should().HaveCount(2);
        objects.Should().Contain(e => e.Path.EndsWith(Path.Combine("objects", "5f", "5ff04807c356f1beed0b86ccf659b44b9983e3fa")));
        objects.Should().Contain(e => e.Path.EndsWith(Path.Combine("objects", "b6", "b62ca8ec10d07e6bf5ac8dae0c8c1d2e6a1e3356")));
        objects.Should().Contain(e => e.Url == "https://resources.download.minecraft.net/b6/b62ca8ec10d07e6bf5ac8dae0c8c1d2e6a1e3356");
        objects.Should().Contain(e => e.Hash == "5ff04807c356f1beed0b86ccf659b44b9983e3fa");
    }

    [Fact]
    public async Task ExtractAsync_CachedIndex_SkipsDownloadAndStillEmitsObjects()
    {
        using var tmp = new TempDir();
        var assetsDir = Path.Combine(tmp.Path, "assets");
        var indexUrl = "https://example.com/indexes/test.json";
        var sha1 = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(IndexJson))).ToLowerInvariant();

        // Pre-seed a matching index on disk; the extractor must not re-download it.
        Directory.CreateDirectory(Path.Combine(assetsDir, "indexes"));
        await File.WriteAllTextAsync(Path.Combine(assetsDir, "indexes", "test.json"), IndexJson);

        var handler = new MockHttpHandler(defaultStatus: HttpStatusCode.InternalServerError);

        var profile = new LaunchProfileBuilder()
            .WithAssetEntry(new AssetEntry
            {
                Id = "test",
                Sha1 = sha1,
                Size = IndexJson.Length,
                TotalSize = 9882,
                Url = indexUrl,
            })
            .Build();

        var extractor = new GameFileExtractor();
        var paths = new PathsConfig { AssetsDirectory = assetsDir };

        var entries = await extractor.ExtractAsync(
            profile, "1.20.4", paths, javaInfo: null, new HttpClient(handler), CancellationToken.None);

        entries.Where(e => e.Name.StartsWith("asset/", StringComparison.Ordinal)).Should().HaveCount(2);
    }

    /// <summary>Disposable temp directory that cleans up after the test.</summary>
    private sealed class TempDir : IDisposable
    {
        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"reengine-{Guid.NewGuid():N}");

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
        }
    }

    /// <summary>Mock HTTP handler that matches specific URLs or returns a default response.</summary>
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _responses = new();
        private readonly HttpStatusCode _defaultStatus;

        public MockHttpHandler(HttpStatusCode defaultStatus = HttpStatusCode.NotFound)
            => _defaultStatus = defaultStatus;

        public void SetResponse(string url, string content) => _responses[url] = content;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri != null && _responses.TryGetValue(request.RequestUri.ToString(), out var content))
            {
                var ok = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) };
                return Task.FromResult(ok);
            }

            var notFound = new HttpResponseMessage(_defaultStatus);
            return Task.FromResult(notFound);
        }
    }
}
