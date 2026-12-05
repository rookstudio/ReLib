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
