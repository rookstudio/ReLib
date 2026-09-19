using FluentAssertions;
using ReLib.Meta.Abstractions.Libraries;

namespace ReLib.Meta.Abstractions.Tests;

public class NativeLibrarySpecTests
{
    [Fact]
    public void ResolveClassifier_ExactVariant_WinsOverFamily()
    {
        var spec = new NativeLibrarySpec
        {
            Natives = new Dictionary<string, string>
            {
                ["linux"] = "natives-linux",
                ["linux-arm64"] = "natives-linux-arm64",
            },
        };

        spec.ResolveClassifier("linux-arm64").Should().Be("natives-linux-arm64");
    }

    [Fact]
    public void ResolveClassifier_FamilyFallback_CoversAVariantOsName()
    {
        var spec = new NativeLibrarySpec
        {
            Natives = new Dictionary<string, string> { ["linux"] = "natives-linux" },
        };

        spec.ResolveClassifier("linux-arm64").Should().Be("natives-linux");
    }

    [Fact]
    public void ResolveClassifier_ArchPlaceholder_FilledWithProcessBitness()
    {
        var spec = new NativeLibrarySpec
        {
            Natives = new Dictionary<string, string> { ["windows"] = "natives-windows-${arch}" },
        };
        var expected = Environment.Is64BitOperatingSystem ? "natives-windows-64" : "natives-windows-32";

        spec.ResolveClassifier("windows").Should().Be(expected);
    }

    [Fact]
    public void ResolveClassifier_UnpublishedOs_IsNull()
    {
        var spec = new NativeLibrarySpec
        {
            Natives = new Dictionary<string, string> { ["linux"] = "natives-linux" },
        };

        spec.ResolveClassifier("windows").Should().BeNull();
    }

    [Fact]
    public void ResolveClassifier_EmptyMap_IsNull()
    {
        var spec = new NativeLibrarySpec { Natives = new Dictionary<string, string>() };

        spec.ResolveClassifier("linux").Should().BeNull();
    }
}
