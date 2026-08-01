using FluentAssertions;
using ReLib.Meta.Abstractions;

namespace ReLib.Meta.Abstractions.Tests;

public class PlatformTests
{
    [Fact]
    public void OsNameMatches_Osx_CoversIntelAndAppleSilicon()
    {
        Platform.OsNameMatches("osx", "osx").Should().BeTrue();
        Platform.OsNameMatches("osx", "osx-arm64").Should().BeTrue();
        Platform.OsNameMatches("osx", "linux").Should().BeFalse();
        Platform.OsNameMatches("osx", "windows").Should().BeFalse();
    }

    [Fact]
    public void OsNameMatches_OsxArm64_OnlyMatchesAppleSilicon()
    {
        Platform.OsNameMatches("osx-arm64", "osx-arm64").Should().BeTrue();
        Platform.OsNameMatches("osx-arm64", "osx").Should().BeFalse();
        Platform.OsNameMatches("osx-arm64", "linux").Should().BeFalse();
    }

    [Theory]
    [InlineData("linux", "linux")]
    [InlineData("windows", "windows")]
    [InlineData("Linux", "linux")]
    [InlineData("Windows", "windows")]
    public void OsNameMatches_OtherNames_MatchExactlyCaseInsensitive(string rule, string actual)
        => Platform.OsNameMatches(rule, actual).Should().BeTrue();

    [Fact]
    public void OsNameMatches_DoesNotCrossMatch()
    {
        Platform.OsNameMatches("linux", "windows").Should().BeFalse();
        Platform.OsNameMatches("windows", "osx").Should().BeFalse();
    }

    [Fact]
    public void PlatformFacts_FollowMojangConventions()
    {
        Platform.OsName.Should().BeOneOf("linux", "windows", "osx", "osx-arm64");
        Platform.ArchName.Should().BeOneOf("x64", "x86", "arm64", "arm32");
        Platform.IsArmMac.Should().Be(Platform.OsName == "osx-arm64");
    }
}
