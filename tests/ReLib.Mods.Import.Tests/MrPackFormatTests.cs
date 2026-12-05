using System.Text.Json;
using FluentAssertions;
using ReLib.Mods.Import.Formats;

namespace ReLib.Mods.Import.Tests;

public class MrPackFormatTests
{
    [Fact]
    public void MrPackIndex_ShouldDeserialize()
    {
        var json = """{"formatVersion":1,"game":"minecraft","versionId":"1.0.0","name":"Test Pack","files":[{"path":"mods/test.jar","hashes":{"sha1":"abc123"},"downloads":["https://example.com/test.jar"],"fileSize":5000}],"dependencies":{"minecraft":"1.21","fabric-loader":"0.15.0"}}""";
        var index = JsonSerializer.Deserialize<MrPackIndex>(json);

        index.Should().NotBeNull();
        index!.FormatVersion.Should().Be(1);
        index.Game.Should().Be("minecraft");
        index.Name.Should().Be("Test Pack");
        index.Files.Should().HaveCount(1);
        index.Files![0].Path.Should().Be("mods/test.jar");
        index.Files[0].Hashes!.Sha1.Should().Be("abc123");
        index.Files[0].Downloads.Should().Contain("https://example.com/test.jar");
        index.Dependencies!.Minecraft.Should().Be("1.21");
        index.Dependencies.FabricLoader.Should().Be("0.15.0");
    }

    [Fact]
    public void MrPackIndex_WithForgeDependencies_ShouldDeserialize()
    {
        var json = """{"formatVersion":1,"game":"minecraft","versionId":"1.0","name":"Forge Pack","files":[],"dependencies":{"minecraft":"1.20.1","forge":"47.2.0"}}""";
        var index = JsonSerializer.Deserialize<MrPackIndex>(json);

        index.Should().NotBeNull();
        index!.Dependencies!.Forge.Should().Be("47.2.0");
        index.Dependencies.FabricLoader.Should().BeNull();
    }
}

public class CurseForgeManifestFormatTests
{
    [Fact]
    public void CurseForgeManifest_ShouldDeserialize()
    {
        var json = """{"manifestType":"minecraftModpack","manifestVersion":1,"name":"Test Pack","version":"1.0","author":"TestAuthor","minecraft":{"version":"1.21","modLoaders":[{"id":"fabric-0.15.0","primary":true}]},"files":[{"projectID":12345,"fileID":67890,"required":true}]}""";
        var manifest = JsonSerializer.Deserialize<CurseForgeManifest>(json);

        manifest.Should().NotBeNull();
        manifest!.ManifestType.Should().Be("minecraftModpack");
        manifest.Name.Should().Be("Test Pack");
        manifest.Version.Should().Be("1.0");
        manifest.Author.Should().Be("TestAuthor");
        manifest.Minecraft.Version.Should().Be("1.21");
        manifest.Minecraft.ModLoaders.Should().HaveCount(1);
        manifest.Minecraft.ModLoaders![0].Id.Should().Be("fabric-0.15.0");
        manifest.Minecraft.ModLoaders[0].Primary.Should().BeTrue();
        manifest.Files.Should().HaveCount(1);
        manifest.Files[0].ProjectId.Should().Be(12345);
        manifest.Files[0].FileId.Should().Be(67890);
        manifest.Files[0].Required.Should().BeTrue();
    }

    [Fact]
    public void CurseForgeManifest_WithForgeLoader_ShouldDeserialize()
    {
        var json = """{"manifestType":"minecraftModpack","manifestVersion":1,"name":"Forge Pack","version":"1.0","minecraft":{"version":"1.20.1","modLoaders":[{"id":"forge-47.2.0","primary":true}]},"files":[]}""";
        var manifest = JsonSerializer.Deserialize<CurseForgeManifest>(json);

        manifest.Should().NotBeNull();
        manifest!.Minecraft.ModLoaders![0].Id.Should().Be("forge-47.2.0");
    }
}
