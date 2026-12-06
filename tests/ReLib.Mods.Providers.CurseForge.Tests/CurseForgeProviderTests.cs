using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;
using ReLib.Mods.Providers.CurseForge;

namespace ReLib.Mods.Providers.CurseForge.Tests;

public class CurseForgeProviderTests : IDisposable
{
    private readonly FakeHttpMessageHandler _handler = new();
    private readonly CurseForgeModProvider _provider;

    private const string V1 = "/v1";

    public CurseForgeProviderTests()
    {
        var http = new HttpClient(_handler) { BaseAddress = new Uri("https://api.curseforge.com/v1/") };
        // SearchAsync/GetFileAsync/GetVersionsAsync require the X-Api-Key header
        // (EnsureApiKeyConfigured); supply it so these tests exercise the real parse/error
        // paths rather than short-circuiting on a missing key.
        http.DefaultRequestHeaders.Add("X-Api-Key", "test-key");
        _provider = new CurseForgeModProvider(http, new ReLibModsConfig { EnableSearchCache = false });
    }

    [Fact]
    public async Task SearchAsync_ShouldParseResults()
    {
        _handler.WhenPath($"{V1}/mods/search", 200, """{"data":[{"id":123,"name":"JEI","slug":"jei","summary":"Recipe Viewer","authors":[{"id":1,"name":"mezz"}],"downloadCount":500000,"isAvailable":true}],"pagination":{"totalCount":1}}""");

        var results = await _provider.SearchAsync("jei");

        results.Should().HaveCount(1);
        results[0].ProjectId.Should().Be("123");
        results[0].Name.Should().Be("JEI");
        results[0].Author.Should().Be("mezz");
        results[0].Downloads.Should().Be(500000);
    }

    [Fact]
    public async Task SearchAsync_ShouldFilterUnavailableMods()
    {
        _handler.WhenPath($"{V1}/mods/search", 200, """{"data":[{"id":1,"name":"Available","slug":"a","summary":"","isAvailable":true},{"id":2,"name":"Unavailable","slug":"b","summary":"","isAvailable":false}],"pagination":{}}""");

        var results = await _provider.SearchAsync("test");
        results.Should().ContainSingle(r => r.Name == "Available");
    }

    [Fact]
    public async Task SearchAsync_ShouldThrowModProviderException_OnApiError()
    {
        _handler.WhenPath($"{V1}/mods/search", 403, """{"error":"API key required"}""");

        await _provider.Invoking(p => p.SearchAsync("test"))
            .Should().ThrowAsync<ModProviderException>();
    }

    [Fact]
    public async Task GetFileAsync_ShouldParseFileResponse()
    {
        _handler.WhenPath($"{V1}/mods/123/files/456", 200, """{"data":{"id":456,"modId":123,"displayName":"JEI-1.21.jar","fileName":"JEI-1.21.jar","downloadUrl":"https://cfdn/file.jar","hashes":[{"value":"abc123","algo":1}]}}""");

        var mod = await _provider.GetFileAsync("123", "456");

        mod.Should().NotBeNull();
        mod!.ProjectId.Should().Be("123");
        mod.FileId.Should().Be("456");
        mod.DownloadUrl.Should().Be("https://cfdn/file.jar");
        mod.Sha1.Should().Be("abc123");
    }

    [Fact]
    public async Task GetFileMetadataAsync_ReturnsExactSizeClassIdHashesAndDependencies()
    {
        var sha1 = new string('a', 40);
        var sha256 = new string('b', 64);
        var fileJson = """
            {"data":{
              "id":456,"modId":123,"displayName":"JEI","fileName":"jei.jar",
              "fileLength":1234,"downloadUrl":"https://cdn.example/jei.jar",
              "fileDate":"2024-01-01T00:00:00Z",
              "gameVersions":["1.20.1","Forge"],
              "hashes":[
                {"value":"SHA1","algo":1},
                {"value":"SHA256","algo":2},
                {"value":"ffffffffffffffffffffffffffffffff","algo":2}
              ],
              "dependencies":[{"modId":111,"relationType":3}]
            }}
            """
            .Replace("SHA1", sha1, StringComparison.Ordinal)
            .Replace("SHA256", sha256, StringComparison.Ordinal);
        _handler.WhenPath($"{V1}/mods/123/files/456", 200, fileJson);
        _handler.WhenPath($"{V1}/mods/123", 200, """
            {"data":{"id":123,"name":"JEI","slug":"jei","summary":"","classId":12}}
            """);

        var metadata = await _provider.GetFileMetadataAsync(123, 456);

        metadata.Should().NotBeNull();
        metadata!.ProjectId.Should().Be(123);
        metadata.FileId.Should().Be(456);
        metadata.FileName.Should().Be("jei.jar");
        metadata.ExactSize.Should().Be(1234);
        metadata.ClassId.Should().Be(12);
        metadata.DownloadUrl.Should().Be("https://cdn.example/jei.jar");
        metadata.ProvenanceUrl.Should().Contain("/v1/mods/123/files/456");
        metadata.Hashes["sha1"].Should().Be(sha1);
        metadata.Hashes["sha256"].Should().Be(sha256);
        metadata.GameVersions.Should().Equal("1.20.1");
        metadata.Loaders.Should().Equal("forge");
        metadata.Dependencies.Should().ContainSingle()
            .Which.Should().Be(new CurseForgeFileDependency(111, 3));
    }

    [Fact]
    public async Task GetFileMetadataListAsync_MapsEveryPageFile()
    {
        _handler.WhenPath($"{V1}/mods/123/files", 200, """
            {"data":[{
              "id":456,"modId":123,"displayName":"JEI","fileName":"jei.jar",
              "fileLength":10,"downloadUrl":"https://cdn.example/jei.jar",
              "hashes":[{"value":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","algo":1}]
            }]}
            """);
        _handler.WhenPath($"{V1}/mods/123", 200, """
            {"data":{"id":123,"name":"JEI","slug":"jei","summary":"","classId":6}}
            """);

        var files = await _provider.GetFileMetadataListAsync(123);

        files.Should().ContainSingle();
        files[0].ClassId.Should().Be(6);
        files[0].Hashes["sha1"].Should().Be(new string('a', 40));
    }

    [Fact]
    public async Task PerRequestApiKey_IsAppliedWithoutMutatingTheSharedClient()
    {
        _handler.WhenPath($"{V1}/mods/search", 200, """
            {"data":[{"id":1,"name":"A","slug":"a","summary":"","isAvailable":true}]}
            """);
        var http = new HttpClient(_handler) { BaseAddress = new Uri("https://api.curseforge.com/v1/") };
        http.DefaultRequestHeaders.Contains("X-Api-Key").Should().BeFalse();
        using var provider = new CurseForgeModProvider(
            "key-123", http, new ReLibModsConfig { EnableSearchCache = false });

        await provider.SearchAsync("a");

        _handler.ApiKeys.Should().Contain("key-123");
        http.DefaultRequestHeaders.Contains("X-Api-Key").Should().BeFalse(
            "the key rides API requests, not the shared transport");
    }

    [Fact]
    public void CanHandle_ShouldCheckSource()
    {
        var curseMod = new Mod { Id = "curseforge:123", Name = "t", FileName = "t.jar", Source = ModSource.CurseForge };
        var manualMod = new Mod { Id = "manual:t.jar", Name = "t", FileName = "t.jar", Source = ModSource.Manual };

        ((IModProvider)_provider).CanHandle(curseMod).Should().BeTrue();
        ((IModProvider)_provider).CanHandle(manualMod).Should().BeFalse();
    }

    /// <summary>The fake handler and the provider (which owns the HttpClient built around it) are
    /// released per test class instance — xUnit creates one instance per test method.</summary>
    public void Dispose()
    {
        _handler.Dispose();
        _provider.Dispose();
    }
}
