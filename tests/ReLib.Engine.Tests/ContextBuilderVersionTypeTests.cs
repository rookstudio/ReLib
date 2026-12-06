using FluentAssertions;
using ReLib.Engine.Placeholders;

namespace ReLib.Engine.Tests;

/// <summary>The calendar-numbered Minecraft scheme (26.4-snapshot-10, 26.4-pre-3,
/// 26.4-rc-1) must classify like the legacy development names, not as releases.</summary>
public sealed class ContextBuilderVersionTypeTests
{
    [Theory]
    [InlineData("1.21.11", "release")]
    [InlineData("26.1", "release")]
    [InlineData("26.3", "release")]
    [InlineData("23w14a", "snapshot")]
    [InlineData("26.4-snapshot-10", "snapshot")]
    [InlineData("26.4-pre-3", "snapshot")]
    [InlineData("26.4-rc-1", "snapshot")]
    [InlineData("1.21-pre1", "snapshot")]
    [InlineData("1.21-rc1", "snapshot")]
    public void DeriveVersionType_ReadsCalendarAndLegacyNames(
        string version, string expected) =>
        ContextBuilder.DeriveVersionType(version, null).Should().Be(expected);
}
