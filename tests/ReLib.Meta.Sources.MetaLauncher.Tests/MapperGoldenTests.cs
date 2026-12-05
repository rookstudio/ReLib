using System.Text.Json;
using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Sources.MetaLauncher.Json;
using ReLib.Meta.Sources.MetaLauncher.Mapping;

namespace ReLib.Meta.Sources.MetaLauncher.Tests;

public class MapperGoldenTests
{
    private static string FixturePath(string relative) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism", relative);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static MetaLauncherVersionJson Load(string uid, string version)
    {
        var json = File.ReadAllText(FixturePath($"{uid}/{version}.json"));
        return JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions)!;
    }

    [Fact]
    public void Map_1_7_10Vanilla_GoldenMatches()
    {
        var dto = Load("net.minecraft", "1.7.10");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        component.Uid.Should().Be("net.minecraft");
        component.Version.Should().Be("1.7.10");
        component.Kind.Should().Be(ComponentKind.Game);
        component.Order.Should().Be(-2);
        component.Fragment.Should().NotBeNull();
        component.Fragment!.MainClass.Should().Be("net.minecraft.client.main.Main");
        component.Fragment.LegacyArguments.Should().Contain("${auth_player_name}");
        component.Fragment.Libraries.Should().NotBeEmpty();
        component.Requires.Should().HaveCount(1);
        component.Requires[0].Suggests.Should().Be("2.9.4-nightly-20150209");
    }

    [Fact]
    public void Map_1_20_4Vanilla_GoldenMatches()
    {
        var dto = Load("net.minecraft", "1.20.4");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        component.Uid.Should().Be("net.minecraft");
        component.Version.Should().Be("1.20.4");
        component.Kind.Should().Be(ComponentKind.Game);
        component.Traits.Should().Contain("FirstThreadOnMacOS");
        component.Traits.Should().Contain("XR:Initial");
        component.JavaRequirement.Should().NotBeNull();
        component.JavaRequirement!.ComponentName.Should().Be("java-runtime-gamma");
        component.Fragment!.MainClass.Should().Be("net.minecraft.client.main.Main");
        component.Fragment.Libraries.Should().NotBeEmpty();
    }

    [Fact]
    public void Map_Forge14_23_5_2860_GoldenMatches()
    {
        var dto = Load("net.minecraftforge", "14.23.5.2860");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        component.Uid.Should().Be("net.minecraftforge");
        component.Version.Should().Be("14.23.5.2860");
        component.Kind.Should().Be(ComponentKind.Loader);
        component.Order.Should().Be(5);
        component.Fragment!.MainClass.Should().Be("net.minecraft.launchwrapper.Launch");
        component.Fragment.Tweakers.Should().Contain("net.minecraftforge.fml.common.launcher.FMLTweaker");
        component.Requires.Should().HaveCount(1);
        component.Requires[0].Uid.Should().Be("net.minecraft");
        component.Requires[0].ExactVersion.Should().Be("1.12.2");
    }

    [Fact]
    public void Map_Fabric0_19_3_GoldenMatches()
    {
        var dto = Load("net.fabricmc.fabric-loader", "0.19.3");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        component.Uid.Should().Be("net.fabricmc.fabric-loader");
        component.Version.Should().Be("0.19.3");
        component.Kind.Should().Be(ComponentKind.Loader);
        component.Order.Should().Be(10);
        component.Fragment!.MainClass.Should().Be("net.fabricmc.loader.impl.launch.knot.KnotClient");
        component.Fragment.LegacyArguments.Should().BeNull();
    }

    [Fact]
    public void Map_Forge47_3_0_ModLauncher_GoldenMatches()
    {
        var dto = Load("net.minecraftforge", "47.3.0");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        component.Uid.Should().Be("net.minecraftforge");
        component.Version.Should().Be("47.3.0");
        component.Kind.Should().Be(ComponentKind.Loader);
        component.Order.Should().Be(5);
        // ForgeWrapper is preserved as the main class — it runs the installer at launch time and
        // sets up the module layer in-process. Rewriting it away is what broke modern Forge.
        component.Fragment!.MainClass.Should().Be("io.github.zekerzhayard.forgewrapper.installer.Main");
        component.Fragment.Tier.Should().Be(LaunchTier.ModLauncher);
        component.Fragment.LegacyArguments.Should().Contain("--launchTarget forgeclient");
        component.Fragment.Tweakers.Should().BeEmpty();
        // ForgeWrapper itself is a launch classpath library.
        component.Fragment.Libraries.Should().Contain(l => l.Name.Contains("ForgeWrapper"));
        // The installer processor toolchain (from mavenFiles) is download-only, kept off -cp.
        component.Fragment.InstallerLibraries.Should()
            .Contain(l => l.Name == "net.minecraftforge:forge:1.20.1-47.3.0:installer");
        component.Fragment.InstallerLibraries.Should()
            .Contain(l => l.Name.Contains("binarypatcher"));
        component.Fragment.Libraries.Should().NotContain(l => l.Name.Contains("binarypatcher"));
        component.Requires.Should().HaveCount(1);
        component.Requires[0].ExactVersion.Should().Be("1.20.1");
    }

    [Fact]
    public void Map_NeoForge20_4_251_GoldenMatches()
    {
        var dto = Load("net.neoforged", "20.4.251");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        component.Uid.Should().Be("net.neoforged");
        component.Version.Should().Be("20.4.251");
        component.Kind.Should().Be(ComponentKind.Loader);
        component.Order.Should().Be(5);
        component.Fragment!.MainClass.Should().Be("io.github.zekerzhayard.forgewrapper.installer.Main");
        component.Fragment.Tier.Should().Be(LaunchTier.ModLauncher);
        component.Fragment!.Libraries.Should().NotBeEmpty();
        component.Fragment.InstallerLibraries.Should()
            .Contain(l => l.Name.Contains(":installer"));
        component.Requires.Should().HaveCount(1);
        component.Requires[0].ExactVersion.Should().Be("1.20.4");
    }

    [Fact]
    public void Map_LwjglPair_PreservesJarAndNativesEntries()
    {
        var dto = Load("org.lwjgl3", "3.2.2");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        var pair = component.Fragment!.Libraries
            .Where(library => library.Name == "org.lwjgl:lwjgl-glfw:3.2.2")
            .ToList();

        pair.Should().HaveCount(2, "the classpath jar and its native payload share one coordinate");
        pair.Should().Contain(library => library.Natives != null);
        pair.Should().Contain(library => library.Url != null);
    }

    [Fact]
    public void Map_LiteLoader1_7_10_04_GoldenMatches()
    {
        var dto = Load("com.mumfrey.liteloader", "1.7.10_04");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        component.Uid.Should().Be("com.mumfrey.liteloader");
        component.Version.Should().Be("1.7.10_04");
        component.Kind.Should().Be(ComponentKind.Loader);
        component.Fragment!.MainClass.Should().Be("net.minecraft.launchwrapper.Launch");
        component.Fragment.Tweakers.Should().Contain("com.mumfrey.liteloader.launch.LiteLoaderTweaker");
        component.Requires.Should().HaveCount(1);
        component.Requires[0].ExactVersion.Should().Be("1.7.10");
    }

    [Fact]
    public void LibraryResolver_TypeA_DirectUrl_ReturnsFromDirectUrl()
    {
        var json = new MetaLauncherLibraryJson
        {
            Name = "test:lib:1.0",
            Downloads = new MetaLauncherDownloadsJson
            {
                Artifact = new MetaLauncherArtifactJson
                {
                    Url = "https://example.com/lib.jar",
                    Sha1 = "abc123",
                    Size = 1024,
                }
            }
        };

        var entry = MetaLauncherLibraryUrlResolver.Resolve(json);

        entry.Url.Should().Be("https://example.com/lib.jar");
        entry.Sha1.Should().Be("abc123");
        entry.Size.Should().Be(1024);
        entry.MavenBaseUrl.Should().BeNull();
    }

    [Fact]
    public void LibraryResolver_TypeA_ExplicitPath_IsPreservedOverMavenName()
    {
        // mcp_config uses Maven's @extension syntax ("...@zip"). The name alone can't be turned
        // into the right on-disk path — only downloads.artifact.path is authoritative. Dropping it
        // is what made ForgeWrapper's installer fail to find the mcp_config zip at launch.
        var json = new MetaLauncherLibraryJson
        {
            Name = "de.oceanlabs.mcp:mcp_config:1.20.1-20230612.114412@zip",
            Downloads = new MetaLauncherDownloadsJson
            {
                Artifact = new MetaLauncherArtifactJson
                {
                    Url = "https://maven.minecraftforge.net/de/oceanlabs/mcp/mcp_config/1.20.1-20230612.114412/mcp_config-1.20.1-20230612.114412.zip",
                    Path = "de/oceanlabs/mcp/mcp_config/1.20.1-20230612.114412/mcp_config-1.20.1-20230612.114412.zip",
                    Sha1 = "deadbeef",
                    Size = 4096,
                }
            }
        };

        var entry = MetaLauncherLibraryUrlResolver.Resolve(json);

        // The @zip extension from the artifact path should be appended to the coordinate name
        entry.Name.Should().EndWith("@zip");
        entry.Url.Should().Be("https://maven.minecraftforge.net/de/oceanlabs/mcp/mcp_config/1.20.1-20230612.114412/mcp_config-1.20.1-20230612.114412.zip");
    }

    [Fact]
    public void LibraryResolver_TypeB_BaseUrl_ReturnsFromMavenCoordinate()
    {
        var json = new MetaLauncherLibraryJson
        {
            Name = "test:lib:1.0",
            Url = "https://maven.example.com/",
        };

        var entry = MetaLauncherLibraryUrlResolver.Resolve(json);

        entry.MavenBaseUrl.Should().Be("https://maven.example.com/");
        entry.Url.Should().BeNull();
    }

    [Fact]
    public void LibraryResolver_HttpUrls_AreUpgradedToHttps()
    {
        // LiteLoader's meta lists its repo (and download server) over plaintext http. A launcher
        // that derives a promise from the bytes it fetches must not fetch them over a tamperable
        // channel, and every such host serves the same path over TLS — so http is upgraded.
        var baseUrl = MetaLauncherLibraryUrlResolver.Resolve(new MetaLauncherLibraryJson
        {
            Name = "org.ow2.asm:asm-all:5.2",
            Url = "http://repo.liteloader.com/",
        });
        baseUrl.MavenBaseUrl.Should().Be("https://repo.liteloader.com/");

        var direct = MetaLauncherLibraryUrlResolver.Resolve(new MetaLauncherLibraryJson
        {
            Name = "test:lib:1.0",
            Downloads = new MetaLauncherDownloadsJson
            {
                Artifact = new MetaLauncherArtifactJson { Url = "http://example.com/lib.jar" },
            },
        });
        direct.Url.Should().Be("https://example.com/lib.jar");
    }

    [Fact]
    public void LibraryResolver_TypeC_Default_DefaultRepo()
    {
        var json = new MetaLauncherLibraryJson
        {
            Name = "test:lib:1.0",
        };

        var entry = MetaLauncherLibraryUrlResolver.Resolve(json);

        entry.MavenBaseUrl.Should().Be(DefaultRepositories.LibrariesMinecraftNet);
        entry.Url.Should().BeNull();
    }

    [Fact]
    public void DetermineKind_FabricLoader_Loader()
    {
        var dto = Load("net.fabricmc.fabric-loader", "0.19.3");
        var kind = MetaLauncherComponentMapper.DetermineKind(dto);
        kind.Should().Be(ComponentKind.Loader);
    }

    [Fact]
    public void DetermineKind_Vanilla_Game()
    {
        var dto = Load("net.minecraft", "1.20.4");
        var kind = MetaLauncherComponentMapper.DetermineKind(dto);
        kind.Should().Be(ComponentKind.Game);
    }

    // Same regression guard as the Upstream mapper's: the main-jar triple must come from one
    // artifact block, so a URL can never be paired with another artifact's digest.
    [Fact]
    public void Map_1_20_4Vanilla_MainJarTripleTakenFromSameArtifact()
    {
        var dto = Load("net.minecraft", "1.20.4");
        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        var artifact = dto.MainJar!.Downloads!.Artifact!;
        component.MainJarSha1.Should().Be(artifact.Sha1);
        component.MainJarSize.Should().Be(artifact.Size).And.BePositive();
        component.MainJarUrl.Should().Be(artifact.Url).And.Contain(artifact.Sha1!);
    }

    [Theory]
    [InlineData("net.minecraftforge", "47.3.0")]
    [InlineData("net.minecraftforge", "14.23.5.2860")]
    [InlineData("org.lwjgl3", "3.3.3")]
    public void Map_ComponentWithoutMainJar_LeavesTripleNull(string uid, string version)
    {
        // Only the game component carries mainJar. A loader or library component must leave the
        // triple null: ProfileMerger takes the client JAR from whichever component declares it,
        // and a bogus non-null here would make the merged profile verify the wrong file.
        var dto = Load(uid, version);
        dto.MainJar.Should().BeNull();

        var component = MetaLauncherComponentMapper.MapToComponent(dto);

        component.MainJarUrl.Should().BeNull();
        component.MainJarSha1.Should().BeNull();
        component.MainJarSize.Should().BeNull();
    }
}
