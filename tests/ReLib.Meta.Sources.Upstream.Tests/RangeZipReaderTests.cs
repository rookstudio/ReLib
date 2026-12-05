using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using ReLib.Meta.Sources.Upstream.Shared;

namespace ReLib.Meta.Sources.Upstream.Tests;

/// <summary>
/// Covers the ranged partial-ZIP read that keeps a Forge/NeoForge metadata lookup from pulling a
/// multi-megabyte installer JAR for one ~16 KB <c>version.json</c>. Everything here is offline: a
/// stub handler serves byte ranges out of an in-memory archive and counts what crossed the wire.
/// </summary>
public class RangeZipReaderTests
{
    private static readonly string[] Candidates = ["version.json", "install_profile.json"];

    private const string VersionJson = """
        { "id": "1.20.1-forge-47.4.10", "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher", "libraries": [] }
        """;

    private const string InstallProfileJson = """
        { "install": { "profileName": "forge" },
          "versionInfo": { "id": "1.12.2-forge-14.23.5.2860", "mainClass": "net.minecraft.launchwrapper.Launch", "libraries": [] } }
        """;

    private const string Url = "https://maven.example/forge-installer.jar";

    [Fact]
    public async Task TryReadEntry_ReadsEntryWithoutTransferringWholeArchive()
    {
        // install_profile.json is written first on purpose: priority must come from the candidate
        // list, not from the order entries happen to appear in the archive.
        var archive = RangeZipTestArchives.BuildZip(
            ("install_profile.json", InstallProfileJson),
            ("version.json", VersionJson),
            ("maven/net/minecraftforge/forge/big.bin", RangeZipTestArchives.Filler(1_500_000)));
        var handler = new RangeStubHandler(archive);
        using var http = new HttpClient(handler);

        var result = await RangeZipReader.TryReadEntryAsync(http, Url, Candidates);

        result.Should().NotBeNull();
        result!.Name.Should().Be("version.json");
        Encoding.UTF8.GetString(result.Content!).Should().Be(VersionJson);

        archive.Length.Should().BeGreaterThan(1_000_000, "the filler entry must not compress away");
        handler.RequestCount.Should().Be(3, "tail window, local header, entry payload");
        handler.BytesTransferred.Should().BeLessThan(100_000)
            .And.BeLessThan(archive.Length / 10);
    }

    [Fact]
    public async Task TryReadEntry_FallsBackToInstallProfile_WhenVersionJsonIsAbsent()
    {
        var handler = new RangeStubHandler(RangeZipTestArchives.BuildZip(("install_profile.json", InstallProfileJson)));
        using var http = new HttpClient(handler);

        var result = await RangeZipReader.TryReadEntryAsync(http, Url, Candidates);

        result!.Name.Should().Be("install_profile.json");
        Encoding.UTF8.GetString(result.Content!).Should().Be(InstallProfileJson);
    }

    [Fact]
    public async Task TryReadEntry_NoCandidatePresent_ReportsReadArchiveWithNoMatch()
    {
        var handler = new RangeStubHandler(RangeZipTestArchives.BuildZip(("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\n")));
        using var http = new HttpClient(handler);

        var result = await RangeZipReader.TryReadEntryAsync(http, Url, Candidates);

        // Non-null with a null Name means "the archive was read, it simply has no such entry" —
        // the caller must NOT re-download the whole file to learn the same thing.
        result.Should().NotBeNull();
        result!.Name.Should().BeNull();
        result.Content.Should().BeNull();
    }

    [Fact]
    public async Task TryReadEntry_CentralDirectoryBeyondTailWindow_IsFetchedSeparately()
    {
        // ~900 padded names put the central directory well past the 64 KB suffix window, so the
        // reader has to issue a second request for it instead of slicing the window.
        var entries = new List<(string, string)> { ("version.json", VersionJson) };
        for (var i = 0; i < 900; i++)
            entries.Add(($"maven/net/minecraftforge/forge/pad-{i:D4}-{new string('x', 70)}.txt", "x"));

        var handler = new RangeStubHandler(RangeZipTestArchives.BuildZip([.. entries]));
        using var http = new HttpClient(handler);

        var result = await RangeZipReader.TryReadEntryAsync(http, Url, Candidates);

        result!.Name.Should().Be("version.json");
        Encoding.UTF8.GetString(result.Content!).Should().Be(VersionJson);
        handler.RequestCount.Should().Be(4, "tail window, central directory, local header, payload");
    }

    [Fact]
    public async Task TryReadEntry_StoredEntry_IsReturnedVerbatim()
    {
        var handler = new RangeStubHandler(RangeZipTestArchives.BuildStoredZip("version.json", VersionJson));
        using var http = new HttpClient(handler);

        var result = await RangeZipReader.TryReadEntryAsync(http, Url, Candidates);

        result!.Name.Should().Be("version.json");
        Encoding.UTF8.GetString(result.Content!).Should().Be(VersionJson);
    }

    [Fact]
    public async Task TryReadEntry_ServerIgnoresRangeHeader_ReturnsNullSoCallerFallsBack()
    {
        var handler = new RangeStubHandler(RangeZipTestArchives.BuildZip(("version.json", VersionJson)), supportRanges: false);
        using var http = new HttpClient(handler);

        var result = await RangeZipReader.TryReadEntryAsync(http, Url, Candidates);

        // 200 OK means the server served the whole file — exactly the transfer being avoided.
        result.Should().BeNull();
    }

    [Fact]
    public async Task TryReadEntry_MissingArtifact_ReturnsNullInsteadOfThrowing()
    {
        var handler = new RangeStubHandler(RangeZipTestArchives.BuildZip(("version.json", VersionJson)), status: HttpStatusCode.NotFound);
        using var http = new HttpClient(handler);

        var result = await RangeZipReader.TryReadEntryAsync(http, Url, Candidates);

        // A dead URL must reach the caller through its existing full-download error path, so that
        // an unavailable Maven mirror still surfaces as MetaSourceUnavailableException.
        result.Should().BeNull();
    }

    [Fact]
    public async Task TryReadEntry_BodyIsNotAZip_ReturnsNull()
    {
        var handler = new RangeStubHandler(Encoding.UTF8.GetBytes("<html><body>403 Forbidden</body></html>"));
        using var http = new HttpClient(handler);

        var result = await RangeZipReader.TryReadEntryAsync(http, Url, Candidates);

        result.Should().BeNull();
    }
}
