using FluentAssertions;
using ReLib.Engine.Launch;
using ReLib.Meta.Abstractions.Libraries;

namespace ReLib.Engine.Tests;

/// <summary>The classifier vocabulary differs between platform rules (<c>osx</c>) and LWJGL
/// artifacts (<c>macos</c>), and between the two metadata shapes. These tests pin both mappings
/// and the no-double-selection rule for architecture variants.</summary>
public class NativeClassifierSelectionTests
{
    [Theory]
    [InlineData("linux", "x64", "natives-linux")]
    [InlineData("linux", "arm64", "natives-linux-arm64")]
    [InlineData("osx", "x64", "natives-macos")]
    [InlineData("osx-arm64", "arm64", "natives-macos-arm64")]
    [InlineData("windows", "x64", "natives-windows")]
    [InlineData("windows", "x86", "natives-windows-x86")]
    [InlineData("windows-arm64", "arm64", "natives-windows-arm64")]
    public void ExpectedClassifier_UsesPlatformArtifactVocabulary(
        string osName, string archName, string expected)
        => NativeClassifierSelection.ExpectedClassifier(osName, archName).Should().Be(expected);

    [Theory]
    [InlineData("osx", "x64", "natives-macos", true)]
    [InlineData("osx-arm64", "arm64", "natives-macos-arm64", true)]
    [InlineData("osx-arm64", "arm64", "natives-macos", false)]
    [InlineData("windows-arm64", "arm64", "natives-windows", false)]
    [InlineData("windows-arm64", "arm64", "natives-windows-arm64", true)]
    [InlineData("windows", "x86", "natives-windows", false)]
    [InlineData("windows", "x86", "natives-windows-x86", true)]
    public void IsPlatformClassifier_SelectsExactlyOneVariant(
        string osName, string archName, string classifier, bool expected)
        => NativeClassifierSelection.IsPlatformClassifier(classifier, osName, archName).Should().Be(expected);

    [Theory]
    [InlineData("org.lwjgl:lwjgl:3.3.3:natives-linux", "natives-linux")]
    [InlineData("org.lwjgl:lwjgl-freetype-natives-macos-arm64:3.3.2", "natives-macos-arm64")]
    [InlineData("org.lwjgl:lwjgl-glfw-natives-windows:3.3.2-lwjgl.1", "natives-windows")]
    public void TryGetStandaloneClassifier_ReadsBothMetadataShapes(
        string coordinate, string expected)
    {
        NativeClassifierSelection.TryGetStandaloneClassifier(coordinate, out var classifier)
            .Should().BeTrue();
        classifier.Should().Be(expected);
    }

    [Theory]
    [InlineData("org.lwjgl:lwjgl:3.3.3")]
    [InlineData("org.lwjgl:lwjgl:3.3.3:sources")]
    [InlineData("broken")]
    public void TryGetStandaloneClassifier_RejectsNonNativeArtifacts(string coordinate)
        => NativeClassifierSelection.TryGetStandaloneClassifier(coordinate, out _).Should().BeFalse();

    [Fact]
    public void IsNativeOnly_CoversLegacyMapAndBothStandaloneShapes()
    {
        NativeClassifierSelection.IsNativeOnly(new LibraryEntry
        {
            Name = "org.lwjgl:lwjgl-platform:2.9.0",
            Natives = new NativeLibrarySpec
            {
                Natives = new Dictionary<string, string> { ["linux"] = "natives-linux" },
            },
        }).Should().BeTrue();

        NativeClassifierSelection.IsNativeOnly(
            new LibraryEntry { Name = "org.lwjgl:lwjgl:3.3.3:natives-linux" }).Should().BeTrue();
        NativeClassifierSelection.IsNativeOnly(
            new LibraryEntry { Name = "org.lwjgl:lwjgl-natives-linux:3.3.3" }).Should().BeTrue();

        NativeClassifierSelection.IsNativeOnly(
            new LibraryEntry { Name = "org.lwjgl:lwjgl:3.3.3" }).Should().BeFalse();
    }
}
