using FluentAssertions;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Meta.Abstractions.Tests;

/// <summary>The three asset layouts Minecraft has shipped, and which index id means which.
/// Values are transcribed from live Mojang metadata: 1.2.5/1.5.2 declare
/// <c>assetIndex.id = "pre-1.6"</c> whose index body carries <c>"map_to_resources": true</c>;
/// 1.6.4/1.7.2 declare <c>"legacy"</c> whose body carries <c>"virtual": true</c>; 1.7.10 onward
/// declare a version-named index with neither flag.</summary>
public class LegacyAssetIndexTests
{
    [Theory]
    [InlineData("pre-1.6", AssetLayout.MapToResources)]
    [InlineData("legacy", AssetLayout.Virtual)]
    [InlineData("1.7.10", AssetLayout.Hashed)]
    [InlineData("1.20.1", AssetLayout.Hashed)]
    [InlineData("17", AssetLayout.Hashed)]
    [InlineData("", AssetLayout.Hashed)]
    public void LayoutForId_MapsMojangIndexIdsOntoTheirLayout(string id, AssetLayout expected)
        => LegacyAssetIndex.LayoutForId(id).Should().Be(expected);

    [Fact]
    public void LayoutForId_NullId_IsTheModernLayout()
        => LegacyAssetIndex.LayoutForId(null).Should().Be(AssetLayout.Hashed);

    [Theory]
    [InlineData("pre-1.6")]
    [InlineData("legacy")]
    public void IsLegacy_BothLegacyLayouts_AreLegacy(string id)
        => LegacyAssetIndex.IsLegacy(Index(id)).Should().BeTrue();

    [Theory]
    [InlineData("1.7.10")]
    [InlineData("1.20.1")]
    public void IsLegacy_ModernLayout_IsNotLegacy(string id)
        => LegacyAssetIndex.IsLegacy(Index(id)).Should().BeFalse();

    [Fact]
    public void IsLegacy_NullIndex_IsNotLegacy()
        => LegacyAssetIndex.IsLegacy(null).Should().BeFalse();

    [Fact]
    public void LayoutFor_ReadsTheIdOffTheEntry()
        => LegacyAssetIndex.LayoutFor(Index("legacy"))
            .Should().Be(AssetLayout.Virtual);

    [Fact]
    public void LayoutFor_NullEntry_IsTheModernLayout()
        => LegacyAssetIndex.LayoutFor(null).Should().Be(AssetLayout.Hashed);

    /// <summary>Only the id decides the layout, so the rest of the entry is filler.</summary>
    private static AssetEntry Index(string id) => new()
    {
        Id = id,
        Sha1 = "0000000000000000000000000000000000000000",
        Size = 1,
        TotalSize = 1,
        Url = "https://example.invalid/index.json",
    };
}
