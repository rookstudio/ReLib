using FluentAssertions;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Installer;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Tests;

/// <summary>Regression tests for the main client JAR download entry.
/// <para>The client JAR is the single largest file an install pulls — roughly 25 MB — and it used to
/// be emitted with no digest at all. Two things followed from that: a truncated or corrupted
/// download was accepted silently, and because the staleness check treats a missing digest as
/// "nothing to compare", the broken copy was never detected on a later launch either. The only
/// repair was for the user to delete the file by hand.</para></summary>
public class GameFileExtractorClientJarTests
{
    private static readonly PathsConfig Paths = new()
    {
        GameDirectory = Path.Combine(Path.GetTempPath(), "relib-clientjar-test"),
    };

    private const string Url = "https://piston-data.mojang.com/v1/objects/deadbeef/client.jar";

    [Fact]
    public void ClientJar_CarriesTheDigestAndSizeFromTheProfile()
    {
        var profile = new LaunchProfile
        {
            MainClass = "M",
            ClientJarUrl = Url,
            ClientJarSha1 = new string('c', 40),
            ClientJarSize = 25_000_000,
        };

        var entry = GameFileExtractor.ExtractClientJar(profile, "1.20.4", Paths);

        entry.Should().NotBeNull();
        entry!.Name.Should().Be("1.20.4.jar");
        entry.Url.Should().Be(Url);
        entry.Hash.Should().Be(new string('c', 40));
        entry.Size.Should().Be(25_000_000);
        // Mojang publishes SHA-1 for the client JAR, which is also the entry default.
        entry.HashAlgorithm.Should().Be(FileHashAlgorithm.Sha1);
    }

    [Fact]
    public void ClientJar_WhenTheSourcePublishesNoDigest_IsStillEmitted()
    {
        // A source with no digest must not cost the user the client JAR itself; the download simply
        // goes unverified, which the installer reports.
        var profile = new LaunchProfile { MainClass = "M", ClientJarUrl = Url };

        var entry = GameFileExtractor.ExtractClientJar(profile, "1.20.4", Paths);

        entry.Should().NotBeNull();
        entry!.Hash.Should().BeNull();
        entry.Size.Should().Be(0);
    }

    [Fact]
    public void ClientJar_WithNoUrl_IsNotEmitted()
    {
        var profile = new LaunchProfile { MainClass = "M", ClientJarSha1 = new string('c', 40) };

        GameFileExtractor.ExtractClientJar(profile, "1.20.4", Paths).Should().BeNull();
    }

    [Fact]
    public void ClientJar_HonorsAnExplicitClientJarPath()
    {
        var explicitPath = Path.Combine(Path.GetTempPath(), "relib-clientjar-test", "custom", "game.jar");
        var profile = new LaunchProfile
        {
            MainClass = "M",
            ClientJarUrl = Url,
            ClientJarSha1 = new string('c', 40),
        };

        var entry = GameFileExtractor.ExtractClientJar(
            profile, "1.20.4", Paths with { ClientJarPath = explicitPath });

        entry!.Path.Should().Be(explicitPath);
    }
}
