using System.Text.Json;
using FluentAssertions;
using ReLib.Meta.Sources.MetaLauncher.Json;

namespace ReLib.Meta.Sources.MetaLauncher.Tests;

public class DtoDeserializationTests
{
    private static string FixturePath(string relative) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism", relative);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public void MetaLauncherVersionJson_Deserialize_1_7_10Fixture_Ok()
    {
        var json = File.ReadAllText(FixturePath("net.minecraft/1.7.10.json"));
        var version = JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions);

        version.Should().NotBeNull();
        version!.Uid.Should().Be("net.minecraft");
        version.Version.Should().Be("1.7.10");
        version.Name.Should().Be("Minecraft");
        version.MainClass.Should().Be("net.minecraft.client.main.Main");
        version.MinecraftArguments.Should().Contain("${auth_player_name}");
        version.Libraries.Should().NotBeEmpty();
    }

    [Fact]
    public void MetaLauncherVersionJson_Deserialize_1_20_4Fixture_Ok()
    {
        var json = File.ReadAllText(FixturePath("net.minecraft/1.20.4.json"));
        var version = JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions);

        version.Should().NotBeNull();
        version!.Uid.Should().Be("net.minecraft");
        version.Version.Should().Be("1.20.4");
        version.Traits.Should().Contain("FirstThreadOnMacOS");
        version.CompatibleJavaMajors.Should().NotBeNull();
    }

    [Fact]
    public void MetaLauncherVersionJson_Deserialize_b1_7_3_NoLibraries()
    {
        var json = File.ReadAllText(FixturePath("net.minecraft/b1.7.3.json"));
        var version = JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions);

        version.Should().NotBeNull();
        version!.Uid.Should().Be("net.minecraft");
        version.Version.Should().Be("b1.7.3");
        version.Libraries.Should().BeNull();
        version.Traits.Should().Contain("legacyLaunch");
    }

    [Fact]
    public void MetaLauncherLibraryJson_Deserialize_WithArtifact_HasFields()
    {
        var json = File.ReadAllText(FixturePath("net.minecraft/1.20.4.json"));
        var version = JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions);

        var lib = version!.Libraries!.First(l => l.Downloads?.Artifact?.Url != null);
        lib.Downloads.Should().NotBeNull();
        lib.Downloads!.Artifact.Should().NotBeNull();
        lib.Downloads.Artifact!.Url.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void MetaLauncherLibraryJson_Deserialize_WithClassifiers_HasNatives()
    {
        var json = File.ReadAllText(FixturePath("net.minecraft/1.7.10.json"));
        var version = JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions);

        var nativesLib = version!.Libraries!
            .FirstOrDefault(l => l.Natives != null && l.Natives.ContainsKey("linux"));
        nativesLib.Should().NotBeNull();
        nativesLib!.Natives!["linux"].Should().Be("natives-linux");
        nativesLib.Downloads!.Classifiers.Should().NotBeNull();
    }

    [Fact]
    public void MetaLauncherVersionJson_Deserialize_ForgeLaunchwrapper_HasTweakers()
    {
        var json = File.ReadAllText(FixturePath("net.minecraftforge/14.23.5.2860.json"));
        var version = JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions);

        version.Should().NotBeNull();
        version!.Tweakers.Should().Contain("net.minecraftforge.fml.common.launcher.FMLTweaker");
        version.MainClass.Should().Be("net.minecraft.launchwrapper.Launch");
    }

    [Fact]
    public void MetaLauncherVersionJson_Deserialize_FabricLoader_HasNoArguments()
    {
        var json = File.ReadAllText(FixturePath("net.fabricmc.fabric-loader/0.19.3.json"));
        var version = JsonSerializer.Deserialize<MetaLauncherVersionJson>(json, JsonOptions);

        version.Should().NotBeNull();
        version!.MinecraftArguments.Should().BeNull();
        version.MainClass.Should().Be("net.fabricmc.loader.impl.launch.knot.KnotClient");
    }
}
