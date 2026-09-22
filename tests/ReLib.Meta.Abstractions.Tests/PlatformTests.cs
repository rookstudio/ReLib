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

    [Theory]
    // A family rule covers every variant of that family — metadata written before the ARM ports
    // must keep applying to ARM machines.
    [InlineData("linux", "linux-arm64")]
    [InlineData("linux", "linux-arm32")]
    [InlineData("linux", "linux-riscv64")]
    [InlineData("windows", "windows-arm64")]
    [InlineData("LINUX", "linux-arm64")]
    public void OsNameMatches_FamilyRule_CoversArchQualifiedVariants(string rule, string actual)
        => Platform.OsNameMatches(rule, actual).Should().BeTrue();

    [Theory]
    // A variant rule is exact-match only: an ARM-only native must never reach an x86_64 classpath.
    [InlineData("linux-arm64", "linux")]
    [InlineData("linux-arm64", "linux-arm32")]
    [InlineData("linux-arm32", "linux-arm64")]
    [InlineData("linux-riscv64", "linux")]
    [InlineData("windows-arm64", "windows")]
    [InlineData("linux-arm64", "windows-arm64")]
    public void OsNameMatches_VariantRule_DoesNotBroaden(string rule, string actual)
        => Platform.OsNameMatches(rule, actual).Should().BeFalse();

    [Theory]
    [InlineData("linux", "linux")]
    [InlineData("linux-arm64", "linux")]
    [InlineData("linux-riscv64", "linux")]
    [InlineData("windows", "windows")]
    [InlineData("windows-arm64", "windows")]
    [InlineData("osx", "osx")]
    [InlineData("osx-arm64", "osx")]
    public void OsFamily_StripsArchitectureQualifier(string osName, string expected)
        => Platform.OsFamily(osName).Should().Be(expected);

    [Fact]
    public void PlatformFacts_FollowMojangConventions()
    {
        Platform.OsName.Should().BeOneOf(
            "linux", "linux-arm64", "linux-arm32", "linux-riscv64",
            "windows", "windows-arm64", "osx", "osx-arm64");
        Platform.ArchName.Should().BeOneOf("x64", "x86", "arm64", "arm32", "riscv64");
        Platform.IsArmMac.Should().Be(Platform.OsName == "osx-arm64");
    }

    [Fact]
    public void OsName_IsAlwaysMatchedByItsOwnFamilyRule()
    {
        // The invariant that keeps pre-ARM metadata working on this machine, whatever it is.
        Platform.OsNameMatches(Platform.OsFamily(Platform.OsName), Platform.OsName)
            .Should().BeTrue();
    }
}
