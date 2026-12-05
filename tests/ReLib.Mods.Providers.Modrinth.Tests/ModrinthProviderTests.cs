using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;
using ReLib.Mods.Providers.Modrinth;

namespace ReLib.Mods.Providers.Modrinth.Tests;

public class ModrinthProviderTests : IDisposable
{
    private readonly FakeHttpMessageHandler _handler = new();
    private readonly ModrinthModProvider _provider;

    // Modrinth API base path from the BaseAddress
    private const string V2 = "/v2";

    public ModrinthProviderTests()
    {
        var http = new HttpClient(_handler) { BaseAddress = new Uri("https://api.modrinth.com/v2/") };
        _provider = new ModrinthModProvider(http, new ReLibModsConfig { EnableSearchCache = false });
    }

    [Fact]
    public async Task SearchAsync_DoesNotMutateSharedClientUserAgent()
    {
        var handler = new FakeHttpMessageHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.modrinth.com/v2/") };
        using var provider = new ModrinthModProvider(
            http, new ReLibModsConfig { UserAgent = "Launcher/9.9", EnableSearchCache = false });
        handler.WhenPath($"{V2}/search", 200, """{"hits":[],"total_hits":0}""");

        await provider.SearchAsync("jei");

        http.DefaultRequestHeaders.UserAgent.Should().BeEmpty(
            "the provider must not mutate a caller-owned HttpClient");
        handler.LastUserAgent.Should().Contain("Launcher/9.9");
    }

    [Fact]
    public async Task SearchAsync_ShouldParseResults()
    {
        _handler.WhenPath($"{V2}/search", 200, """{"hits":[{"project_id":"abc","title":"JEI","description":"Recipe Viewer","author":"mezz","slug":"jei","downloads":5000}],"total_hits":1}""");

        var results = await _provider.SearchAsync("jei");

        results.Should().HaveCount(1);
        results[0].ProjectId.Should().Be("jei");
        results[0].Name.Should().Be("JEI");
        results[0].Author.Should().Be("mezz");
        results[0].Downloads.Should().Be(5000);
    }

    [Fact]
    public async Task SearchAsync_ShouldUseSlugAsProjectId()
    {
        _handler.WhenPath($"{V2}/search", 200, """{"hits":[{"project_id":"abc123","title":"Sodium","description":"FPS","author":"CaffeineMC","slug":"sodium"}],"total_hits":1}""");

        var results = await _provider.SearchAsync("sodium");

        results[0].ProjectId.Should().Be("sodium");
    }

    [Fact]
    public async Task SearchAsync_ShouldReturnEmpty_OnNoResults()
    {
        _handler.WhenPath($"{V2}/search", 200, """{"hits":[],"total_hits":0}""");

        var results = await _provider.SearchAsync("zzz_nonexistent_zzz");
        results.Should().BeEmpty();
    }

    [Fact]
    public async Task SearchAsync_ShouldThrowModProviderException_OnApiError()
    {
        _handler.WhenPath($"{V2}/search", 500, "{}");

        await _provider.Invoking(p => p.SearchAsync("test"))
            .Should().ThrowAsync<ModProviderException>();
    }

    [Fact]
    public async Task GetLatestVersionAsync_ShouldReturnBestMatch()
    {
        _handler.WhenPath($"{V2}/project/abc/version", 200, """[{"id":"v2","project_id":"abc","name":"JEI 1.21","version_number":"2.0","files":[{"hashes":{"sha1":"def456"},"url":"https://dl2.jar","filename":"jei-1.21-2.0.jar","primary":true,"size":2000}],"game_versions":["1.21"],"loaders":["fabric"],"date_published":"2024-07-01T00:00:00"}]""");

        var mod = await _provider.GetLatestVersionAsync("abc", "1.21", "fabric");

        mod.Should().NotBeNull();
        mod!.Version.Should().Be("2.0");
        mod.FileId.Should().Be("v2");
    }

    [Fact]
    public async Task GetLatestVersionAsync_ShouldReturnNull_WhenNoMatchingVersion()
    {
        _handler.WhenPath($"{V2}/project/abc/version", 200, """[{"id":"v1","project_id":"abc","name":"JEI","version_number":"1.0","files":[],"game_versions":["1.20"],"loaders":[],"date_published":"2024-01-01T00:00:00"}]""");

        var mod = await _provider.GetLatestVersionAsync("abc", "1.21", "fabric");
        mod.Should().BeNull();
    }

    [Fact]
    public void CanHandle_ShouldCheckSource()
    {
        var modrinthMod = new Mod { Id = "modrinth:abc", Name = "t", FileName = "t.jar", Source = ModSource.Modrinth };
        var curseMod = new Mod { Id = "curseforge:123", Name = "t", FileName = "t.jar", Source = ModSource.CurseForge };

        ((IModProvider)_provider).CanHandle(modrinthMod).Should().BeTrue();
        ((IModProvider)_provider).CanHandle(curseMod).Should().BeFalse();
    }

    /// <summary>The fake handler and the provider (which owns the HttpClient built around it) are
    /// released per test class instance — xUnit creates one instance per test method.</summary>
    public void Dispose()
    {
        _handler.Dispose();
        _provider.Dispose();
    }
}
