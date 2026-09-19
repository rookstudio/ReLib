using FluentAssertions;
using ReLib.Meta.Abstractions.Libraries;

namespace ReLib.Meta.Abstractions.Tests;

public class MinecraftAssetStoreTests
{
    [Fact]
    public void ObjectUrl_FansOutOnTheFirstTwoHexDigits()
    {
        const string hash = "abcdef0123456789abcdef0123456789abcdef01";

        MinecraftAssetStore.ObjectUrl(hash).Should()
            .Be(MinecraftAssetStore.BaseUrl + "ab/" + hash);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a")]
    public void ObjectUrl_RefusesAHashItCannotFanOut(string hash)
    {
        var act = () => MinecraftAssetStore.ObjectUrl(hash);

        act.Should().Throw<ArgumentException>();
    }
}
