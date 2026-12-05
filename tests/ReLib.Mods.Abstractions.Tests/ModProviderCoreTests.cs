using System.Net;
using System.Text;
using FluentAssertions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;

namespace ReLib.Mods.Abstractions.Tests;

public class ModProviderCoreTests
{
    private const string AnyJson = """{"ok":true}""";

    private static ModProviderCore CreateCore(HttpMessageHandler handler, ReLibModsConfig? config = null)
        => new(new HttpClient(handler), config ?? new ReLibModsConfig { EnableSearchCache = false }, ModSource.Modrinth);

    private static ReLibModsConfig Config(int maxRetries, bool enableSearchCache = false)
        => new() { EnableSearchCache = enableSearchCache, MaxRetries = maxRetries };

    private static Mod DownloadableMod(string url = "https://files.example/mod.jar")
        => new()
        {
            Id = "modrinth:abc",
            Name = "Test Mod",
            FileName = "mod-1.0.jar",
            Source = ModSource.Modrinth,
            DownloadUrl = url,
        };

    private static ModVersionCandidate Candidate(
        string id, DateTime published, string[] gameVersions, string[]? loaders = null)
        => new()
        {
            Id = id,
            DisplayName = id,
            FileName = $"{id}.jar",
            DownloadUrl = $"https://files.example/{id}.jar",
            GameVersions = gameVersions,
            Loaders = loaders ?? [],
            PublishedAt = published,
        };

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public Func<HttpResponseMessage> Respond { get; set; } =
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(AnyJson, Encoding.UTF8) };

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(Respond());
        }
    }

    private static CountingHandler Handler(Func<HttpResponseMessage> respond)
    {
        var handler = new CountingHandler();
        handler.Respond = respond;
        return handler;
    }

    // ── Retry ──────────────────────────────────────────────────

    [Fact]
    public async Task GetJson_RetriesTransientFailures_ThenSucceeds()
    {
        var handler = new CountingHandler();
        handler.Respond = () => handler.Calls == 3
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"ok":true}""", Encoding.UTF8) }
            : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        var core = CreateCore(handler, Config(maxRetries: 3));

        var result = await core.GetJsonAsync<TestJson>(AnyUrl, JsonOptions);

        result.Should().NotBeNull();
        result!.Ok.Should().BeTrue();
        handler.Calls.Should().Be(3);
    }

    [Fact]
    public async Task GetJson_ThrowsModProviderException_AfterRetriesExhausted()
    {
        var handler = Handler(() => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var core = CreateCore(handler, Config(maxRetries: 2));

        var act = () => core.GetJsonAsync<TestJson>(AnyUrl, JsonOptions);

        await act.Should().ThrowAsync<ModProviderException>();
        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task GetJson_ThrowsImmediately_OnPermanentClientError()
    {
        var handler = Handler(() => new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("no key") });
        var core = CreateCore(handler, Config(maxRetries: 3));

        var act = () => core.GetJsonAsync<TestJson>(AnyUrl, JsonOptions);

        await act.Should().ThrowAsync<ModProviderException>();
        handler.Calls.Should().Be(1);
    }

    // ── Download with retry ────────────────────────────────────

    [Fact]
    public async Task OpenDownloadStream_RetriesTransientStatus_ThenSucceeds()
    {
        var handler = new CountingHandler();
        handler.Respond = () => handler.Calls == 3
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("jar-content", Encoding.UTF8) }
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        var core = CreateCore(handler, Config(maxRetries: 3));

        var stream = await core.OpenDownloadStreamAsync(DownloadableMod());

        using var reader = new StreamReader(stream);
        (await reader.ReadToEndAsync()).Should().Be("jar-content");
        handler.Calls.Should().Be(3);
    }

    [Fact]
    public async Task OpenDownloadStream_ThrowsModDownloadException_OnPermanent4xx()
    {
        var handler = Handler(() => new HttpResponseMessage(HttpStatusCode.NotFound));
        var core = CreateCore(handler);

        var act = () => core.OpenDownloadStreamAsync(DownloadableMod());

        await act.Should().ThrowAsync<ModDownloadException>();
        handler.Calls.Should().Be(1);
    }

    [Fact]
    public async Task OpenDownloadStream_ThrowsModDownloadException_AfterRetriesExhausted()
    {
        var handler = Handler(() => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        var core = CreateCore(handler, Config(maxRetries: 2));

        var act = () => core.OpenDownloadStreamAsync(DownloadableMod());

        await act.Should().ThrowAsync<ModDownloadException>();
        handler.Calls.Should().Be(2);
    }

    [Fact]
    public async Task OpenDownloadStream_ThrowsModNotFoundException_WhenNoUrl()
    {
        var core = CreateCore(new CountingHandler());

        var act = () => core.OpenDownloadStreamAsync(DownloadableMod(url: null!));

        await act.Should().ThrowAsync<ModNotFoundException>();
    }

    // ── Search cache ───────────────────────────────────────────

    [Fact]
    public async Task SearchCached_FetchesOnce_ThenServesFromCache()
    {
        var fetches = 0;
        var core = CreateCore(new CountingHandler(), Config(maxRetries: 3, enableSearchCache: true));

        var first = await core.SearchCachedAsync("jei", 20, 0, null, null, async ct =>
        {
            fetches++;
            return await Task.FromResult<IReadOnlyList<ModSearchResult>>(Array.Empty<ModSearchResult>());
        });
        var second = await core.SearchCachedAsync("jei", 20, 0, null, null, async ct =>
        {
            fetches++;
            return await Task.FromResult<IReadOnlyList<ModSearchResult>>(Array.Empty<ModSearchResult>());
        });

        fetches.Should().Be(1);
    }

    [Fact]
    public async Task SearchCached_EmptyQuery_ReturnsEmptyWithoutFetching()
    {
        var fetched = false;
        var core = CreateCore(new CountingHandler());

        var results = await core.SearchCachedAsync("   ", 20, 0, null, null, async ct =>
        {
            fetched = true;
            return await Task.FromResult<IReadOnlyList<ModSearchResult>>(Array.Empty<ModSearchResult>());
        });

        results.Should().BeEmpty();
        fetched.Should().BeFalse();
    }

    // ── Version filtering ───────────────────────────────────────

    [Fact]
    public void SelectLatest_PicksMostRecent_MatchingGameVersion()
    {
        var candidates = new[]
        {
            Candidate("old", new DateTime(2024, 1, 1), ["1.20.4"]),
            Candidate("new", new DateTime(2024, 6, 1), ["1.20.4"]),
            Candidate("other", new DateTime(2024, 7, 1), ["1.21"]),
        };

        var latest = ModProviderCore.SelectLatest(candidates, "1.20.4", loader: null);

        latest!.Id.Should().Be("new");
    }

    [Fact]
    public void SelectLatest_EmptyMcVersion_ReturnsMostRecentCandidate()
    {
        var candidates = new[]
        {
            Candidate("old", new DateTime(2024, 1, 1), ["1.20.4"]),
            Candidate("new", new DateTime(2024, 6, 1), ["1.20.4"]),
        };

        var latest = ModProviderCore.SelectLatest(candidates, "", loader: null);

        latest!.Id.Should().Be("new");
    }

    [Fact]
    public void SelectLatest_FiltersByLoader_CaseInsensitive()
    {
        var candidates = new[]
        {
            Candidate("forge", new DateTime(2024, 6, 1), ["1.20.4"], ["forge"]),
            Candidate("fabric", new DateTime(2024, 7, 1), ["1.20.4"], ["fabric"]),
        };

        var latest = ModProviderCore.SelectLatest(candidates, "1.20.4", "FABRIC");

        latest!.Id.Should().Be("fabric");
    }

    [Fact]
    public void SelectLatest_ExplicitLoaderWithNoMatch_ReturnsNull()
    {
        var candidates = new[]
        {
            Candidate("unknown-loader", new DateTime(2024, 6, 1), ["1.20.4"], ["neoforge"]),
        };

        ModProviderCore.SelectLatest(candidates, "1.20.4", "fabric").Should().BeNull();
    }

    [Fact]
    public void SelectLatest_NoGameVersionMatch_ReturnsNull()
    {
        var candidates = new[]
        {
            Candidate("old", new DateTime(2024, 1, 1), ["1.20.4"]),
        };

        ModProviderCore.SelectLatest(candidates, "1.21", loader: null).Should().BeNull();
    }

    // ── Helpers ────────────────────────────────────────────────

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private const string AnyUrl = "https://api.example/any";

    private sealed record TestJson
    {
        public bool Ok { get; init; }
    }
}
