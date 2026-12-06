using FluentAssertions;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Resolution.Graph;
using ReLib.Meta.Resolution.Graph.Internal;
using ReLib.TestKit.Builders;

namespace ReLib.Meta.Resolution.Tests;

public class RequirementMatcherTests
{
    private static MetaComponentRef Ref(string uid, string version, bool recommended = false, string? mc = null, string? mcRange = null)
        => new()
        {
            Uid = uid,
            Version = version,
            Recommended = recommended,
            McVersion = mc,
            McVersionRange = mcRange,
        };

    private static MetaComponent Component(string uid, string version)
        => new MetaComponentBuilder().WithUid(uid).WithVersion(version).Build();

    private static readonly MetaRequirement AnyIntermediary = new() { Uid = "net.fabricmc.intermediary" };

    [Fact]
    public void Match_UidOnly_WhenIntermediaryAlreadyResolved_ReturnsIt()
    {
        // The loader requires the intermediary; the graph already resolved version 1.20.1.
        var index = new[]
        {
            Ref("net.fabricmc.intermediary", "26.3-snapshot-7", recommended: true, mc: "26.3-snapshot-7"),
            Ref("net.fabricmc.intermediary", "1.20.1", mc: "1.20.1"),
        };
        var resolved = new[] { Component("net.fabricmc.intermediary", "1.20.1") };

        var match = RequirementMatcher.Match(AnyIntermediary, index, resolved, SuggestStrategy.UseRecommended);

        match.Should().NotBeNull();
        match!.Version.Should().Be("1.20.1");
    }

    [Fact]
    public void Match_UidOnly_WhenMinecraftResolved_PicksCompatibleIntermediary()
    {
        // Regression: a version-less requirement must not blindly pick the newest index entry —
        // the intermediary is indexed per Minecraft version, and the newest one requires a
        // different Minecraft (26.3-snapshot-7) than the pinned game (1.20.1).
        var index = new[]
        {
            Ref("net.fabricmc.intermediary", "26.3-snapshot-7", recommended: true, mc: "26.3-snapshot-7"),
            Ref("net.fabricmc.intermediary", "1.20.1", mc: "1.20.1"),
        };
        var resolved = new[] { Component(WellKnownUids.Minecraft, "1.20.1") };

        var match = RequirementMatcher.Match(AnyIntermediary, index, resolved, SuggestStrategy.UseRecommended);

        match.Should().NotBeNull();
        match!.Version.Should().Be("1.20.1");
    }

    [Fact]
    public void Match_UidOnly_WithMcRange_PicksVersionInsideRange()
    {
        var index = new[]
        {
            Ref("net.fabricmc.intermediary", "1.20.4", recommended: true, mcRange: "[1.20.4,1.20.5]"),
            Ref("net.fabricmc.intermediary", "1.20.1", mcRange: "[1.20,1.20.1]"),
        };
        var resolved = new[] { Component(WellKnownUids.Minecraft, "1.20.1") };

        var match = RequirementMatcher.Match(AnyIntermediary, index, resolved, SuggestStrategy.UseRecommended);

        match.Should().NotBeNull();
        match!.Version.Should().Be("1.20.1");
    }

    [Theory]
    [InlineData("[26.3-snapshot-9,26.3-snapshot-10]", "26.3-snapshot-10", true)]
    [InlineData("[26.3-snapshot-9,26.3-snapshot-10]", "26.3-snapshot-11", false)]
    [InlineData("[26.3-snapshot-9,26.3-snapshot-10]", "26.3-snapshot-8", false)]
    [InlineData("[26.1,26.3]", "26.1.1", true)]
    public void McRangeContains_ComparesCalendarRevisionsNumerically(
        string range, string version, bool expected) =>
        RequirementMatcher.McRangeContains(range, version).Should().Be(expected);

    [Fact]
    public void Match_UidOnly_NoConstraints_PicksRecommended()
    {
        var index = new[]
        {
            Ref("com.example:foo", "1.0.0", recommended: true),
            Ref("com.example:foo", "0.9.0"),
        };

        var match = RequirementMatcher.Match(new MetaRequirement { Uid = "com.example:foo" }, index, [], SuggestStrategy.UseRecommended);

        match.Should().NotBeNull();
        match!.Version.Should().Be("1.0.0");
    }
}
