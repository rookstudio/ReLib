using System.Globalization;
using System.Net;
using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Sources.Upstream.Loader;
using ReLib.Meta.Sources.Upstream.Shared;

namespace ReLib.Meta.Sources.Upstream.Tests;

public class UpstreamLoaderSourceTests
{
    private const string GameVersions = """
        [
          { "version": "1.20.4", "stable": true },
          { "version": "1.20.4-pre1", "stable": true },
          { "version": "24w14a", "stable": false }
        ]
        """;

    private const string Loaders = """
        [
          { "loader": { "version": "0.15.11", "stable": true } },
          { "loader": { "version": "0.16.0", "stable": false } }
        ]
        """;

    private const string KnotProfile = """
        {
          "id": "fabric-loader-0.15.11-1.20.4",
          "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
          "inheritsFrom": "1.20.4",
          "libraries": []
        }
        """;

    private static string GameVersionsUrl(LoaderData data) => data.GameVersionsUrl!;
    private static string LoadersUrl(LoaderData data, string gameVersion) =>
        string.Format(CultureInfo.InvariantCulture, data.LoadersUrlFormat!, gameVersion);
    private static string ProfileUrl(LoaderData data, string gameVersion, string loaderVersion) =>
        string.Format(CultureInfo.InvariantCulture, data.ProfileUrlFormat!, gameVersion, loaderVersion);

    private static HttpClient CreateClient(Dictionary<string, string> responses)
        => new(new StubHandler(responses));

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, string> _responses;

        public StubHandler(Dictionary<string, string> responses) => _responses = responses;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            if (_responses.TryGetValue(request.RequestUri!.AbsoluteUri, out var body))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body),
                });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    // ── Knot shape (Fabric, Quilt) ──────────────────────────────

    [Fact]
    public async Task KnotLoader_GetIndex_EnumeratesStableGameVersions()
    {
        var data = LoaderData.Fabric();
        var http = CreateClient(new Dictionary<string, string>
        {
            [GameVersionsUrl(data)] = GameVersions,
            [LoadersUrl(data, "1.20.4")] = Loaders,
            [LoadersUrl(data, "1.20.4-pre1")] = Loaders,
        });
        var source = new UpstreamLoaderSource(data, http);

        var refs = await source.GetIndexAsync();

        refs.Should().HaveCount(4);
        refs.All(r => r.Uid == "net.fabricmc.fabric-loader").Should().BeTrue();
        refs.Should().Contain(r => r.Version == "fabric-loader-0.15.11-1.20.4");
        refs.Should().Contain(r => r.Version == "fabric-loader-0.16.0-1.20.4");
        refs.Should().Contain(r => r.Version == "fabric-loader-0.15.11-1.20.4-pre1");
        refs.Single(r => r.Version == "fabric-loader-0.15.11-1.20.4").Recommended.Should().BeTrue();
        refs.Single(r => r.Version == "fabric-loader-0.16.0-1.20.4").ReleaseType.Should().Be("beta");
        // Fabric skips pre-release game versions for the recommended flag
        refs.Where(r => r.Version.EndsWith("1.20.4-pre1", StringComparison.Ordinal)).All(r => r.Recommended == false).Should().BeTrue();
        // Unstable game versions are never queried
        refs.Should().NotContain(r => r.Version.EndsWith("24w14a", StringComparison.Ordinal));
    }

    [Fact]
    public async Task QuiltLoader_GetIndex_RecommendsStableLoadersOnPreReleases()
    {
        var data = LoaderData.Quilt();
        var http = CreateClient(new Dictionary<string, string>
        {
            [GameVersionsUrl(data)] = GameVersions,
            [LoadersUrl(data, "1.20.4")] = Loaders,
            [LoadersUrl(data, "1.20.4-pre1")] = Loaders,
        });
        var source = new UpstreamLoaderSource(data, http);

        var refs = await source.GetIndexAsync();

        // Quilt recommends stable loaders even on pre-release game versions
        refs.Single(r => r.Version == "quilt-loader-0.15.11-1.20.4-pre1").Recommended.Should().BeTrue();
        refs.All(r => r.Uid == "org.quiltmc.quilt-loader").Should().BeTrue();
    }

    [Fact]
    public async Task KnotLoader_GetComponent_MapsPistonProfile()
    {
        var data = LoaderData.Fabric();
        var http = CreateClient(new Dictionary<string, string>
        {
            [ProfileUrl(data, "1.20.4", "0.15.11")] = KnotProfile,
        });
        var source = new UpstreamLoaderSource(data, http);

        var component = await source.GetComponentAsync(
            "net.fabricmc.fabric-loader", "fabric-loader-0.15.11-1.20.4");

        component.Should().NotBeNull();
        component!.Uid.Should().Be("net.fabricmc.fabric-loader");
        component.Version.Should().Be("fabric-loader-0.15.11-1.20.4");
        component.Name.Should().Be("Fabric Loader 0.15.11");
        component.Kind.Should().Be(ComponentKind.Loader);
        component.Order.Should().Be(10);
        component.Fragment!.Tier.Should().Be(LaunchTier.Vanilla);
        component.Requires.Should().ContainSingle(r => r.Uid == "net.minecraft" && r.ExactVersion == "1.20.4");
    }

    [Fact]
    public async Task UpstreamLoaderSource_WrongUid_ReturnsNull()
    {
        var data = LoaderData.Fabric();
        var http = CreateClient(new Dictionary<string, string>());
        var source = new UpstreamLoaderSource(data, http);

        var component = await source.GetComponentAsync("net.minecraft", "fabric-loader-0.15.11-1.20.4");

        component.Should().BeNull();
    }

    [Fact]
    public void TryParseProfileId_RoundTripsCompositeId()
    {
        var id = UpstreamLoaderSource.GetProfileId("quilt-loader-", "0.24.0", "1.20.4");

        UpstreamLoaderSource.TryParseProfileId(
            "quilt-loader-", id, out var gameVersion, out var loaderVersion).Should().BeTrue();
        gameVersion.Should().Be("1.20.4");
        loaderVersion.Should().Be("0.24.0");
    }

    [Theory]
    [InlineData("0.15.11", "1.20.4-pre1")]
    [InlineData("0.15.11-beta.1", "1.20.4")]
    [InlineData("0.15.11", "24w14a")]
    [InlineData("0.15.11", "26.4-snapshot-10")]
    [InlineData("0.15.11-beta.1", "26.1")]
    public void TryParseProfileId_RoundTripsHyphenatedVersions(string loader, string game)
    {
        var id = UpstreamLoaderSource.GetProfileId("fabric-loader-", loader, game);

        UpstreamLoaderSource.TryParseProfileId("fabric-loader-", id, out var parsedGame, out var parsedLoader)
            .Should().BeTrue();
        parsedGame.Should().Be(game);
        parsedLoader.Should().Be(loader);
    }

    [Fact]
    public void TryParseProfileId_WrongPrefix_ReturnsFalse()
    {
        UpstreamLoaderSource.TryParseProfileId(
            "fabric-loader-", "quilt-loader-0.24.0-1.20.4", out _, out _).Should().BeFalse();
    }

    // ── Maven shape (Forge, NeoForge) ───────────────────────────

    [Fact]
    public async Task MavenLoader_GetIndex_ParsesMetadataXml()
    {
        var data = LoaderData.Forge();
        const string metadata = """
            <metadata>
              <groupId>net.minecraftforge</groupId>
              <artifactId>forge</artifactId>
              <versioning>
                <versions>
                  <version>1.20.1-47.3.0</version>
                  <version>1.20.1-47.4.10</version>
                </versions>
              </versioning>
            </metadata>
            """;
        var http = CreateClient(new Dictionary<string, string>
        {
            [data.MavenMetadataUrl!] = metadata,
        });
        var source = new UpstreamLoaderSource(data, http);

        var refs = await source.GetIndexAsync();

        refs.Should().HaveCount(2);
        refs.Should().Contain(r => r.Version == "1.20.1-47.4.10" && r.Name == "Forge 47.4.10");
        refs.All(r => r.Uid == "net.minecraftforge" && r.Recommended == false).Should().BeTrue();
    }

    [Fact]
    public void NeoForge_DisplayVersion_IsTheVersionItself()
    {
        LoaderData.NeoForge().DisplayVersion!("20.4.251").Should().Be("20.4.251");
        LoaderData.Forge().DisplayVersion!("1.20.1-47.4.10").Should().Be("47.4.10");
    }

    // ── Shared tier rules ───────────────────────────────────────

    [Theory]
    [InlineData("cpw.mods.bootstraplauncher.BootstrapLauncher", LaunchTier.ModLauncher)]
    [InlineData("cpw.mods.modlauncher.Launcher", LaunchTier.ModLauncher)]
    [InlineData("net.minecraft.launchwrapper.Launch", LaunchTier.LaunchWrapper)]
    [InlineData("net.fabricmc.loader.impl.launch.knot.KnotClient", LaunchTier.Vanilla)]
    [InlineData(null, null)]
    public void LaunchTierRules_ClassifiesMainClass(string? mainClass, LaunchTier? expected)
    {
        LaunchTierRules.DetermineTier(mainClass).Should().Be(expected);
    }

    [Fact]
    public void MavenLoader_RequiresProcessorsForForge113PlusAndNeoForge()
    {
        using var http = new HttpClient(new StubHandler(new Dictionary<string, string>()));
        var forge = new UpstreamLoaderSource(LoaderData.Forge(), http);
        var neoForge = new UpstreamLoaderSource(LoaderData.NeoForge(), http);

        forge.RequiresInstallerProcessing("1.12.2-14.23.5.2860").Should().BeFalse(
            "legacy Forge ships a complete LaunchWrapper profile and needs no processors");
        forge.RequiresInstallerProcessing("1.13.2-25.0.219").Should().BeTrue();
        forge.RequiresInstallerProcessing("1.20.1-47.4.10").Should().BeTrue();
        neoForge.RequiresInstallerProcessing("20.4.251").Should().BeTrue();
    }

    [Fact]
    public void PistonMapper_CarriesInstallerProcessingReadinessIntoTheFragment()
    {
        var json = new ReLib.Meta.Sources.Upstream.Mojang.Json.PistonVersionJson
        {
            Id = "1.20.1-forge-47.4.10",
            MainClass = "cpw.mods.bootstraplauncher.BootstrapLauncher",
            Libraries = [],
        };

        var component = PistonComponentMapper.MapToComponent(
            json,
            uid: "net.minecraftforge",
            version: "1.20.1-47.4.10",
            name: "Forge 47.4.10",
            kind: ComponentKind.Loader,
            requiresInstallerProcessing: true);

        component.Fragment!.RequiresInstallerProcessing.Should().BeTrue();
        component.Fragment!.Tier.Should().Be(LaunchTier.ModLauncher);
    }

    [Fact]
    public async Task MavenLoader_Component_CarriesInstallerProfileAndToolchain()
    {
        const string versionJson = """
            { "id": "1.20.1-forge-47.4.10",
              "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
              "libraries": [] }
            """;
        const string installProfile = """
            {
              "version": "1.20.1-forge-47.4.10",
              "minecraft": "1.20.1",
              "data": {
                "PATCHED": { "client": "[net.minecraftforge:forge:1.20.1-47.4.10:client]" },
                "BINPATCH": { "client": "/data/client.lzma" }
              },
              "libraries": [
                { "name": "net.minecraftforge:installertools:1.4.1",
                  "downloads": { "artifact": { "url": "https://example.invalid/installertools.jar",
                    "path": "net/minecraftforge/installertools/1.4.1/installertools-1.4.1.jar",
                    "sha1": "0000000000000000000000000000000000000000", "size": 1 } } }
              ],
              "processors": [
                { "jar": "net.minecraftforge:installertools:1.4.1",
                  "classpath": [],
                  "args": ["--task", "TEST"] }
              ]
            }
            """;
        var archive = RangeZipTestArchives.BuildZip(
            ("version.json", versionJson),
            ("install_profile.json", installProfile));
        var installerUrl = LoaderData.Forge().InstallerJarUrl!("1.20.1-47.4.10");
        var sha1 = Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(archive));
        using var http = new HttpClient(new RangeStubHandler(
            archive,
            textRoutes: new Dictionary<string, string>
            {
                [installerUrl + ".sha1"] = sha1,
            }));
        var source = new UpstreamLoaderSource(LoaderData.Forge(), http);

        var component = await source.GetComponentAsync(
            "net.minecraftforge", "1.20.1-47.4.10");

        component.Should().NotBeNull();
        component!.Fragment!.RequiresInstallerProcessing.Should().BeTrue();
        var installer = component.Fragment.Installer;
        installer.Should().NotBeNull();
        installer!.InstallerJar.Name.Should().Contain(":installer");
        installer.InstallerJar.Sha1.Should().Be(sha1);
        installer.Data["PATCHED"].Client.Should().Contain(":client]");
        installer.Processors.Should().ContainSingle();
        component.Fragment.InstallerLibraries.Should().Contain(
            library => library.Name == "net.minecraftforge:installertools:1.4.1");
    }

    [Fact]
    public async Task MavenLoader_InvalidVersionJson_IsMalformedNotMissing()
    {
        const string installProfile = """
            { "spec": 1, "minecraft": "1.20.1", "processors": [] }
            """;
        var archive = RangeZipTestArchives.BuildZip(
            ("version.json", "{ this is not JSON"),
            ("install_profile.json", installProfile));
        using var http = new HttpClient(new RangeStubHandler(archive));
        var source = new UpstreamLoaderSource(LoaderData.Forge(), http);

        var act = () => source.GetComponentAsync("net.minecraftforge", "1.20.1-47.4.10");

        await act.Should().ThrowAsync<MalformedResponseException>()
            .WithMessage("*installer metadata is not valid JSON*");
    }

    [Fact]
    public async Task MavenLoader_InstallerWithoutVersionJson_IsMalformedNotMissing()
    {
        var archive = RangeZipTestArchives.BuildZip(
            ("README.txt", "no installer metadata here"));
        using var http = new HttpClient(new RangeStubHandler(archive));
        var source = new UpstreamLoaderSource(LoaderData.Forge(), http);

        var act = () => source.GetComponentAsync("net.minecraftforge", "1.20.1-47.4.10");

        await act.Should().ThrowAsync<MalformedResponseException>()
            .WithMessage("*contains no readable version.json*");
    }
}
