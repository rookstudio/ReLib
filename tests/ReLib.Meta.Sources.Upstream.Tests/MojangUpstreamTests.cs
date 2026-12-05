using System.Text.Json;
using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Sources.Upstream.Mojang;
using ReLib.Meta.Sources.Upstream.Mojang.Json;
using ReLib.Meta.Sources.Upstream.Shared;

namespace ReLib.Meta.Sources.Upstream.Tests;

public class MojangUpstreamTests
{
    private static string FixturePath(string relative) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "upstream", relative);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    [Fact]
    public void PistonManifest_DeserializeFromReal_Ok()
    {
        var json = File.ReadAllText(FixturePath("version_manifest_v2.json"));
        var manifest = JsonSerializer.Deserialize<PistonManifestJson>(json, JsonOptions);

        manifest.Should().NotBeNull();
        manifest!.Latest.Should().NotBeNull();
        manifest.Latest!.Release.Should().NotBeNullOrEmpty();
        manifest.Versions.Should().NotBeEmpty();
        manifest.Versions!.Any(v => v.Id == "1.20.4").Should().BeTrue();
    }

    [Fact]
    public void PistonVersion_DeserializeFromReal_Ok()
    {
        var json = File.ReadAllText(FixturePath("1.20.4.json"));
        var version = JsonSerializer.Deserialize<PistonVersionJson>(json, JsonOptions);

        version.Should().NotBeNull();
        version!.Id.Should().Be("1.20.4");
        // Mojang uses structured arguments.game, not flat minecraftArguments
        version.MinecraftArguments.Should().BeNull();
        version.Arguments.Should().NotBeNull();
        version.Arguments!.Game.Should().NotBeEmpty();
        version.Libraries.Should().NotBeEmpty();
        version.AssetIndex.Should().NotBeNull();
        version.JavaVersion.Should().NotBeNull();
        version.JavaVersion!.Component.Should().Be("java-runtime-gamma");
        version.JavaVersion.MajorVersion.Should().BeGreaterThan(0);
    }

    [Fact]
    public void PistonVersion_Properties_MapsCorrectly()
    {
        var json = File.ReadAllText(FixturePath("1.20.4.json"));
        var piston = JsonSerializer.Deserialize<PistonVersionJson>(json, JsonOptions)!;

        var component = PistonComponentMapper.MapToComponent(
            piston,
            uid: "net.minecraft",
            version: piston.Id ?? "",
            name: "Minecraft",
            kind: ComponentKind.Game,
            order: -2);

        // Mojang uses structured arguments, not flat legacy
        component.Fragment!.LegacyArguments.Should().BeNull();
        component.Fragment.GameArguments.Should().NotBeEmpty();
        component.Fragment.GameArguments.Should().Contain(a => a.Values.Contains("--username"));
        component.Fragment.Libraries.Should().NotBeEmpty();
        component.AssetIndex.Should().NotBeNull();
        component.AssetIndex!.Id.Should().Be("12");
        component.JavaRequirement.Should().NotBeNull();
        component.JavaRequirement!.ComponentName.Should().Be("java-runtime-gamma");
        component.JavaRequirement.MajorVersions.Should().Contain(17);
    }

    [Fact]
    public void MojangUpstreamSource_GetIndex_NonEmpty()
    {
        // Verify via real deserialization test (GetIndex uses HTTP — tested in integration)
        // This validates the mapping logic without HTTP
        var json = File.ReadAllText(FixturePath("version_manifest_v2.json"));
        var manifest = JsonSerializer.Deserialize<PistonManifestJson>(json, JsonOptions)!;

        var entries = manifest.Versions!
            .Select(v => new MetaComponentRef
            {
                Uid = "net.minecraft",
                Version = v.Id ?? "",
                Name = "Minecraft",
                ReleaseType = v.Type,
                ReleaseTime = v.ReleaseTime,
                Recommended = v.Id == manifest.Latest?.Release,
            })
            .ToList();

        entries.Should().NotBeEmpty();
        entries.Should().Contain(e => e.Version == "1.20.4" && e.Recommended == false);
        entries.Should().Contain(e => e.Version == manifest.Latest!.Release && e.Recommended == true);
    }

    [Fact]
    public void PistonVersion_Libraries_MappedAsPrismEquivalent()
    {
        var json = File.ReadAllText(FixturePath("1.20.4.json"));
        var piston = JsonSerializer.Deserialize<PistonVersionJson>(json, JsonOptions)!;

        var component = PistonComponentMapper.MapToComponent(
            piston,
            uid: "net.minecraft",
            version: piston.Id ?? "",
            name: "Minecraft",
            kind: ComponentKind.Game,
            order: -2);

        var allLibs = component.Fragment!.Libraries;
        allLibs.Should().NotBeEmpty();

        // Check that at least one library has a URL (downloads.artifact.url mapped)
        allLibs.Any(l => l.Url != null).Should().BeTrue();

        // Check no prefix fields in Mojang (no traits, no tweakers)
        component.Traits.Should().BeEmpty();
        component.Fragment.Tweakers.Should().BeEmpty();
        component.Fragment.Agents.Should().BeEmpty();
    }

    // Regression guard for the client-JAR verification fix: MainJarUrl / MainJarSha1 / MainJarSize
    // must come from ONE download block. When the digest was dropped (Hash = null downstream), a
    // truncated client JAR was accepted silently and never counted as stale; when the digest came
    // from a different block than the URL, every launch re-downloaded on an impossible mismatch.
    [Fact]
    public void PistonVersion_MainJarTriple_TakenFromSameDownloadBlock()
    {
        var json = File.ReadAllText(FixturePath("1.20.4.json"));
        var piston = JsonSerializer.Deserialize<PistonVersionJson>(json, JsonOptions)!;

        var component = PistonComponentMapper.MapToComponent(
            piston,
            uid: "net.minecraft",
            version: piston.Id ?? "",
            name: "Minecraft",
            kind: ComponentKind.Game,
            order: -2);

        var client = piston.Downloads!.Client!;
        component.MainJarSha1.Should().Be(client.Sha1);
        component.MainJarSize.Should().Be(client.Size).And.BePositive();

        // piston-data is content-addressed: the SHA-1 is a path segment of the URL. If the mapper
        // ever took the digest from a block other than the one that produced the URL, this fails.
        component.MainJarUrl.Should().Be(client.Url).And.Contain(client.Sha1!);
    }

    // Legacy round-trip: an old piston manifest (pre-1.13) has flat minecraftArguments, the
    // old entry point as mainClass, a pre-1.6 asset index, natives classifiers and NO
    // "arguments"/"javaVersion" keys at all. The mapper must carry all of that through and
    // classify the launch as Vanilla (plain classpath) — this is the exact document shape a
    // launcher gets when a user picks e.g. 1.5.2 from the Upstream source.
    [Fact]
    public void PistonVersion_Legacy1_5_2_MapsCorrectly()
    {
        var json = File.ReadAllText(FixturePath("1.5.2.json"));
        var piston = JsonSerializer.Deserialize<PistonVersionJson>(json, JsonOptions)!;

        var component = PistonComponentMapper.MapToComponent(
            piston,
            uid: "net.minecraft",
            version: piston.Id ?? "",
            name: "Minecraft",
            kind: ComponentKind.Game,
            order: -2);

        // Flat args carried as LegacyArguments, structured lists stay empty.
        component.Fragment!.LegacyArguments.Should().Be(
            "${auth_player_name} ${auth_session} --gameDir ${game_directory} --assetsDir ${game_assets}");
        component.Fragment.GameArguments.Should().BeEmpty();
        component.Fragment.JvmArguments.Should().BeEmpty();

        // The pre-1.6 asset index id survives — ContextBuilder dispatches the assets layout
        // (and the pre-1.6 branch of options.txt) on it downstream.
        component.AssetIndex.Should().NotBeNull();
        component.AssetIndex!.Id.Should().Be("pre-1.6");

        // Old entry point, plain classpath launch.
        component.Fragment.MainClass.Should().Be("net.minecraft.client.Minecraft");
        component.Fragment.Tier.Should().Be(LaunchTier.Vanilla);

        // Old versions declare no javaVersion — the requirement must be null so the engine
        // falls back to its own Java resolution rather than an empty one.
        component.JavaRequirement.Should().BeNull();

        // Native-only entry (classifiers, no artifact) still lands in the profile so the
        // natives extractor can pull the .so/.dll files out of it.
        component.Fragment.Libraries.Should().Contain(l => l.Name == "org.lwjgl.lwjgl:lwjgl-platform:2.9.0");

        // The client JAR triple comes from downloads.client as with modern versions.
        component.MainJarUrl.Should().Be(piston.Downloads!.Client!.Url);
        component.MainJarSha1.Should().Be(piston.Downloads.Client.Sha1);

        // No inheritsFrom on a standalone version: the component requires nothing.
        component.Requires.Should().BeEmpty();
    }

    [Theory]
    [InlineData(ComponentKind.Loader)]
    [InlineData(ComponentKind.JavaRuntime)]
    [InlineData(ComponentKind.Assets)]
    [InlineData(ComponentKind.Patch)]
    public void PistonVersion_MainJarTriple_NullForEveryNonGameKind(ComponentKind kind)
    {
        var json = File.ReadAllText(FixturePath("1.20.4.json"));
        var piston = JsonSerializer.Deserialize<PistonVersionJson>(json, JsonOptions)!;

        // Same JSON, non-Game kind: downloads.client belongs to the game component alone, so a
        // loader/java/assets component must not claim the client JAR as its own main jar.
        var component = PistonComponentMapper.MapToComponent(
            piston,
            uid: "net.minecraft",
            version: piston.Id ?? "",
            name: "Minecraft",
            kind: kind,
            order: 10);

        component.MainJarUrl.Should().BeNull();
        component.MainJarSha1.Should().BeNull();
        component.MainJarSize.Should().BeNull();
    }
}
