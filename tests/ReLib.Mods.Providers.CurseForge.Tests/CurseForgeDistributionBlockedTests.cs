using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Providers.CurseForge.Tests;

/// <summary>A CurseForge file the API declines to serve to third-party clients must surface as
/// the typed <see cref="CurseForgeDistributionBlockedException"/> carrying the mod's own page —
/// not as "not found", not as a network error, and never as an attempted download.
/// <para>Every response here is canned; the fake handler serves the documented
/// <c>GetMod</c> / <c>GetModFile</c> shapes and records every URI it is asked for.</para></summary>
public class CurseForgeDistributionBlockedTests : IDisposable
{
    private const string V1 = "/v1";
    private const string ProjectId = "123";
    private const string FileId = "456";
    private const string WebsiteUrl = "https://www.curseforge.com/minecraft/mc-mods/walled-mod";
    private const string DownloadUrl = "https://example.invalid/cdn/WalledMod-1.21.jar";

    private readonly FakeHttpMessageHandler _handler = new();
    private readonly CurseForgeModProvider _provider;

    public CurseForgeDistributionBlockedTests()
    {
        var http = new HttpClient(_handler) { BaseAddress = new Uri("https://api.curseforge.com/v1/") };
        http.DefaultRequestHeaders.Add("X-Api-Key", "test-key");
        _provider = new CurseForgeModProvider(http, new ReLibModsConfig { EnableSearchCache = false });
    }

    /// <summary>Canned <c>GetMod</c> payload, field-for-field against CurseForgeModData.</summary>
    private void GivenMod(bool? allowModDistribution, string? websiteUrl = WebsiteUrl)
    {
        var allow = allowModDistribution switch
        {
            true => ",\"allowModDistribution\":true",
            false => ",\"allowModDistribution\":false",
            _ => "",
        };
        var links = websiteUrl == null
            ? "\"links\":{}"
            : "\"links\":{\"websiteUrl\":\"" + websiteUrl + "\"}";

        _handler.WhenPath(
            V1 + "/mods/" + ProjectId,
            200,
            "{\"data\":{\"id\":123,\"name\":\"Walled Mod\",\"slug\":\"walled-mod\","
            + "\"summary\":\"A mod whose author opted out of third-party distribution\","
            + "\"authors\":[{\"id\":7,\"name\":\"someone\"}],\"downloadCount\":1000,"
            + "\"dateModified\":\"2025-01-15T00:00:00Z\",\"isAvailable\":true,"
            + links + allow + "}}");
    }

    /// <summary>Canned file object, field-for-field against CurseForgeFileData.</summary>
    private static string FileJson(string? downloadUrl)
    {
        var url = downloadUrl == null ? "null" : "\"" + downloadUrl + "\"";
        return "{\"id\":456,\"modId\":123,\"displayName\":\"WalledMod-1.21.jar\","
            + "\"fileName\":\"WalledMod-1.21.jar\",\"fileDate\":\"2025-01-15T00:00:00Z\","
            + "\"fileLength\":5000,\"downloadUrl\":" + url + ","
            + "\"gameVersions\":[\"1.21\",\"Fabric\"],"
            + "\"hashes\":[{\"value\":\"abc123\",\"algo\":1}],\"releaseType\":1}";
    }

    /// <summary>Canned <c>GetModFile</c> response.</summary>
    private void GivenFile(string? downloadUrl) =>
        _handler.WhenPath(
            V1 + "/mods/" + ProjectId + "/files/" + FileId,
            200,
            "{\"data\":" + FileJson(downloadUrl) + "}");

    /// <summary>Canned <c>GetModFiles</c> page holding the one file above.</summary>
    private void GivenFilesPage(string? downloadUrl) =>
        _handler.WhenPath(
            V1 + "/mods/" + ProjectId + "/files",
            200,
            "{\"data\":[" + FileJson(downloadUrl) + "]}");

    // ── (a) allowModDistribution: false, downloadUrl present ────────────

    [Fact]
    public async Task GetFileAsync_WhenAuthorOptedOut_ShouldThrowBlockedCarryingWebsiteUrl()
    {
        GivenMod(allowModDistribution: false);
        GivenFile(DownloadUrl);

        var ex = (await _provider.Invoking(p => p.GetFileAsync(ProjectId, FileId))
                .Should().ThrowAsync<CurseForgeDistributionBlockedException>())
            .Which;

        ex.Reason.Should().Be(CurseForgeDistributionBlockReason.AuthorOptedOut);
        ex.ModWebsiteUrl.Should().Be(WebsiteUrl);
        ex.ModName.Should().Be("Walled Mod");
        ex.ProjectId.Should().Be(ProjectId);
        ex.FileId.Should().Be(FileId);
        ex.FileName.Should().Be("WalledMod-1.21.jar");
        ex.ErrorCode.Should().Be(CurseForgeDistributionBlockedException.Code);
    }

    [Fact]
    public async Task GetFileAsync_WhenAuthorOptedOut_ShouldNotRequestTheWithheldArtifact()
    {
        GivenMod(allowModDistribution: false);
        GivenFile(DownloadUrl);

        await _provider.Invoking(p => p.GetFileAsync(ProjectId, FileId))
            .Should().ThrowAsync<CurseForgeDistributionBlockedException>();

        // The API handed over a URL; honouring the opt-out means never fetching it.
        _handler.Requests.Should().NotContain(uri => uri.AbsoluteUri == DownloadUrl);
        _handler.Requests.Should().OnlyContain(uri => uri.Host == "api.curseforge.com");
    }

    // ── (b) allowModDistribution: true, downloadUrl null ────────────────

    [Fact]
    public async Task GetFileAsync_WhenApiWithholdsTheUrl_ShouldThrowBlockedCarryingWebsiteUrl()
    {
        GivenMod(allowModDistribution: true);
        GivenFile(null);

        var ex = (await _provider.Invoking(p => p.GetFileAsync(ProjectId, FileId))
                .Should().ThrowAsync<CurseForgeDistributionBlockedException>())
            .Which;

        ex.Reason.Should().Be(CurseForgeDistributionBlockReason.NoDownloadUrl);
        ex.ModWebsiteUrl.Should().Be(WebsiteUrl);
        ex.FileName.Should().Be("WalledMod-1.21.jar");
        ex.ErrorCode.Should().Be(CurseForgeDistributionBlockedException.Code);
    }

    // ── (c) both signals ────────────────────────────────────────────────

    [Fact]
    public async Task GetFileAsync_WhenBothSignalsBlock_ShouldReportBothReasons()
    {
        GivenMod(allowModDistribution: false);
        GivenFile(null);

        var ex = (await _provider.Invoking(p => p.GetFileAsync(ProjectId, FileId))
                .Should().ThrowAsync<CurseForgeDistributionBlockedException>())
            .Which;

        ex.Reason.Should().Be(
            CurseForgeDistributionBlockReason.AuthorOptedOut | CurseForgeDistributionBlockReason.NoDownloadUrl);
        ex.Reason.HasFlag(CurseForgeDistributionBlockReason.AuthorOptedOut).Should().BeTrue();
        ex.Reason.HasFlag(CurseForgeDistributionBlockReason.NoDownloadUrl).Should().BeTrue();
        ex.Message.Should().Contain(WebsiteUrl);
    }

    // ── (d) control: the normal downloadable case ───────────────────────

    [Fact]
    public async Task GetFileAsync_WhenDistributionAllowed_ShouldResolveTheMod()
    {
        GivenMod(allowModDistribution: true);
        GivenFile(DownloadUrl);

        var mod = await _provider.GetFileAsync(ProjectId, FileId);

        mod.Should().NotBeNull();
        mod!.DownloadUrl.Should().Be(DownloadUrl);
        mod.FileId.Should().Be(FileId);
        mod.Sha1.Should().Be("abc123");
        // Resolution alone must not fetch the artifact.
        _handler.Requests.Should().OnlyContain(uri => uri.Host == "api.curseforge.com");
    }

    [Fact]
    public async Task GetFileAsync_WhenAllowModDistributionIsAbsent_ShouldTrustThePublishedUrl()
    {
        // The API omits the flag on some responses. An absent flag is "unknown", and a
        // published downloadUrl is the API's own authorization, so resolution proceeds.
        GivenMod(allowModDistribution: null);
        GivenFile(DownloadUrl);

        var mod = await _provider.GetFileAsync(ProjectId, FileId);

        mod.Should().NotBeNull();
        mod!.DownloadUrl.Should().Be(DownloadUrl);
    }

    [Fact]
    public async Task GetFileAsync_WhenModLookupFails_ShouldStillBlockAWithheldUrl()
    {
        // No mock for /v1/mods/123 — the mod lookup 404s. The withheld URL blocks on its own.
        GivenFile(null);

        var ex = (await _provider.Invoking(p => p.GetFileAsync(ProjectId, FileId))
                .Should().ThrowAsync<CurseForgeDistributionBlockedException>())
            .Which;

        ex.Reason.Should().Be(CurseForgeDistributionBlockReason.NoDownloadUrl);
        ex.ModWebsiteUrl.Should().BeNull();
        // Without a page to point at, the message still tells the user what to do.
        ex.Message.Should().Contain("CurseForge page");
    }

    // ── Distinguishable from the other outcomes, by type ────────────────

    [Fact]
    public async Task GetFileAsync_WhenFileIsUnknown_ShouldReturnNullNotBlocked()
    {
        _handler.WhenPath(V1 + "/mods/" + ProjectId + "/files/" + FileId, 404, "{\"error\":\"not found\"}");

        var mod = await _provider.GetFileAsync(ProjectId, FileId);

        mod.Should().BeNull();
    }

    [Fact]
    public async Task GetFileAsync_WhenUnauthorized_ShouldThrowProviderExceptionNotBlocked()
    {
        _handler.WhenPath(V1 + "/mods/" + ProjectId + "/files/" + FileId, 403, "{\"error\":\"API key required\"}");

        var ex = (await _provider.Invoking(p => p.GetFileAsync(ProjectId, FileId))
                .Should().ThrowAsync<ModProviderException>())
            .Which;

        ex.Should().NotBeOfType<CurseForgeDistributionBlockedException>();
        ex.HttpStatusCode.Should().Be(403);
    }

    [Fact]
    public async Task BlockedException_ShouldBeDistinguishableWithoutMatchingAMessage()
    {
        GivenMod(allowModDistribution: false);
        GivenFile(null);

        var ex = (await _provider.Invoking(p => p.GetFileAsync(ProjectId, FileId))
                .Should().ThrowAsync<ModsException>())
            .Which;

        // A caller holding only the abstractions branches on the stable code; one holding the
        // provider branches on the type. Neither needs the message.
        ex.ErrorCode.Should().Be("DISTRIBUTION_BLOCKED");
        ex.Should().BeOfType<CurseForgeDistributionBlockedException>();
        ex.ErrorCode.Should().NotBe("MOD_NOT_FOUND");
        ex.ErrorCode.Should().NotBe("PROVIDER_ERROR");
        ex.ErrorCode.Should().NotBe("DOWNLOAD_FAILED");
    }

    // ── The latest-version path blocks identically ──────────────────────

    [Fact]
    public async Task GetLatestVersionAsync_WhenAuthorOptedOut_ShouldThrowBlocked()
    {
        GivenMod(allowModDistribution: false);
        GivenFilesPage(DownloadUrl);

        var ex = (await _provider.Invoking(p => p.GetLatestVersionAsync(ProjectId, "1.21", "fabric"))
                .Should().ThrowAsync<CurseForgeDistributionBlockedException>())
            .Which;

        ex.Reason.Should().Be(CurseForgeDistributionBlockReason.AuthorOptedOut);
        ex.ModWebsiteUrl.Should().Be(WebsiteUrl);
        _handler.Requests.Should().NotContain(uri => uri.AbsoluteUri == DownloadUrl);
    }

    [Fact]
    public async Task GetLatestVersionAsync_WhenApiWithholdsTheUrl_ShouldThrowBlocked()
    {
        GivenMod(allowModDistribution: true);
        GivenFilesPage(null);

        var ex = (await _provider.Invoking(p => p.GetLatestVersionAsync(ProjectId, "1.21", "fabric"))
                .Should().ThrowAsync<CurseForgeDistributionBlockedException>())
            .Which;

        ex.Reason.Should().Be(CurseForgeDistributionBlockReason.NoDownloadUrl);
    }

    [Fact]
    public async Task GetLatestVersionAsync_WhenDistributionAllowed_ShouldResolveTheMod()
    {
        GivenMod(allowModDistribution: true);
        GivenFilesPage(DownloadUrl);

        var mod = await _provider.GetLatestVersionAsync(ProjectId, "1.21", "fabric");

        mod.Should().NotBeNull();
        mod!.DownloadUrl.Should().Be(DownloadUrl);
        mod.McVersion.Should().Be("1.21");
        mod.Loader.Should().Be("fabric");
    }

    // ── Listing and update checks stay usable for a blocked mod ─────────

    [Fact]
    public async Task GetVersionsAsync_WhenDistributionBlocked_ShouldStillListVersions()
    {
        GivenMod(allowModDistribution: false);
        GivenFilesPage(null);

        var versions = await _provider.GetVersionsAsync(ProjectId);

        // Seeing that a version exists is not distributing it; only resolution blocks.
        versions.Should().HaveCount(1);
        versions[0].DownloadUrl.Should().BeNull();
    }

    [Fact]
    public async Task CheckForUpdateAsync_WhenDistributionBlocked_ShouldStillReportAnUpdate()
    {
        GivenMod(allowModDistribution: false);
        GivenFilesPage(null);

        var installed = new Mod
        {
            Id = ModSource.CurseForge + ":" + ProjectId,
            Name = "Walled Mod",
            FileName = "WalledMod-1.20.jar",
            Source = ModSource.CurseForge,
            ProjectId = ProjectId,
            FileId = "111",
            McVersion = "1.21",
            Loader = "fabric",
        };

        var hasUpdate = await _provider.CheckForUpdateAsync(installed);

        hasUpdate.Should().BeTrue();
    }

    // ── Nothing is ever downloaded on a blocked path ────────────────────

    [Fact]
    public async Task OpenDownloadStreamAsync_ForAModWithNoUrl_ShouldNotIssueARequest()
    {
        var blocked = new Mod
        {
            Id = ModSource.CurseForge + ":" + ProjectId,
            Name = "Walled Mod",
            FileName = "WalledMod-1.21.jar",
            Source = ModSource.CurseForge,
            DownloadUrl = null,
        };

        await _provider.Invoking(p => p.OpenDownloadStreamAsync(blocked))
            .Should().ThrowAsync<ModNotFoundException>();

        _handler.Requests.Should().BeEmpty();
    }

    /// <summary>The fake handler and the provider (which owns the HttpClient built around it) are
    /// released per test class instance — xUnit creates one instance per test method.</summary>
    public void Dispose()
    {
        _handler.Dispose();
        _provider.Dispose();
    }
}
