using System.Net;
using FluentAssertions;
using ReLib.Meta.Sources.Upstream.Shared;

namespace ReLib.Meta.Sources.Upstream.Tests;

/// <summary>
/// The Forge/NeoForge metadata path reads its version JSON out of an installer JAR on Maven. These
/// tests pin the contract around that: prefer the cheap ranged read, fall back to a full download
/// when the server will not serve ranges, and keep reporting a dead artifact as a transport error.
/// </summary>
public class InstallerJarClientTests
{
    private const string JarUrl = "https://maven.example/net/minecraftforge/forge/installer.jar";

    private const string ModernVersionJson = """
        { "id": "1.20.1-forge-47.4.10",
          "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
          "libraries": [] }
        """;

    private const string LegacyInstallProfileJson = """
        { "install": { "profileName": "forge", "target": "1.12.2-forge-14.23.5.2860" },
          "versionInfo": { "id": "1.12.2-forge-14.23.5.2860",
                           "mainClass": "net.minecraft.launchwrapper.Launch",
                           "minecraftArguments": "--tweakClass net.minecraftforge.fml.common.launcher.FMLTweaker",
                           "libraries": [] } }
        """;

    [Fact]
    public async Task GetVersionJson_ReadsModernInstaller_WithoutDownloadingIt()
    {
        var archive = RangeZipTestArchives.BuildZip(
            ("version.json", ModernVersionJson),
            ("install_profile.json", """{ "spec": 1 }"""),
            ("maven/net/minecraftforge/forge/big.bin", RangeZipTestArchives.Filler(1_500_000)));
        var handler = new RangeStubHandler(archive);
        using var http = new HttpClient(handler);

        var result = await InstallerJarClient.GetVersionJsonFromJarAsync(http, JarUrl);

        result.Should().NotBeNull();
        result!.Id.Should().Be("1.20.1-forge-47.4.10");
        result.MainClass.Should().Be("cpw.mods.bootstraplauncher.BootstrapLauncher");
        // Two ranged documents (version.json and install_profile.json) each need the central
        // directory, so the ceiling is a little higher than a single-entry read; still a small
        // fraction of the archive.
        handler.BytesTransferred.Should().BeLessThan(archive.Length / 8);
    }

    [Fact]
    public async Task GetVersionJson_LegacyInstaller_UnwrapsVersionInfoEnvelope()
    {
        // Pre-1.13 Forge ships no version.json: the version JSON is nested inside
        // install_profile.json under "versionInfo", and must be unwrapped on the ranged path too.
        var handler = new RangeStubHandler(
            RangeZipTestArchives.BuildZip(("install_profile.json", LegacyInstallProfileJson)));
        using var http = new HttpClient(handler);

        var result = await InstallerJarClient.GetVersionJsonFromJarAsync(http, JarUrl);

        result.Should().NotBeNull();
        result!.Id.Should().Be("1.12.2-forge-14.23.5.2860");
        result.MainClass.Should().Be("net.minecraft.launchwrapper.Launch");
        result.MinecraftArguments.Should().Contain("FMLTweaker");
    }

    [Fact]
    public async Task GetVersionJson_ServerWithoutRangeSupport_FallsBackToFullDownload()
    {
        var archive = RangeZipTestArchives.BuildZip(("version.json", ModernVersionJson));
        var handler = new RangeStubHandler(archive, supportRanges: false);
        using var http = new HttpClient(handler);

        var result = await InstallerJarClient.GetVersionJsonFromJarAsync(http, JarUrl);

        result!.Id.Should().Be("1.20.1-forge-47.4.10");
        handler.RequestCount.Should().Be(2, "one rejected ranged attempt, then the full download");
    }

    [Fact]
    public async Task GetVersionJson_ArchiveWithoutEitherEntry_ReturnsNullWithoutRedownloading()
    {
        var handler = new RangeStubHandler(
            RangeZipTestArchives.BuildZip(("META-INF/MANIFEST.MF", "Manifest-Version: 1.0\n")));
        using var http = new HttpClient(handler);

        var result = await InstallerJarClient.GetVersionJsonFromJarAsync(http, JarUrl);

        result.Should().BeNull();
        handler.RequestCount.Should().Be(1, "the central directory already proved the entry is absent");
    }

    [Fact]
    public async Task GetVersionJson_MissingArtifact_StillThrowsTransportError()
    {
        // UpstreamLoaderSource turns this into MetaSourceUnavailableException; swallowing it in the
        // ranged path would silently degrade a dead Maven mirror into "this loader has no versions".
        var handler = new RangeStubHandler([], status: HttpStatusCode.NotFound);
        using var http = new HttpClient(handler);

        var act = () => InstallerJarClient.GetVersionJsonFromJarAsync(http, JarUrl);

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Fact]
    public async Task GetVersionJson_ErrorPageServedWith200_ReturnsNull()
    {
        var handler = new RangeStubHandler(System.Text.Encoding.UTF8.GetBytes("<html>404 not found</html>"));
        using var http = new HttpClient(handler);

        var result = await InstallerJarClient.GetVersionJsonFromJarAsync(http, JarUrl);

        result.Should().BeNull();
    }
}
