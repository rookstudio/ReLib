using FluentAssertions;
using ReLib.Meta.Abstractions.Evaluation;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Resolution.Merging;

namespace ReLib.Meta.Resolution.Tests;

/// <summary>Regression tests for the dedup key.
/// <para>The shapes here are transcribed from real metadata: LWJGL 3.1.x–3.2.x is published as
/// <em>two entries carrying a byte-identical three-part coordinate</em> — one classpath jar and one
/// native payload. A coordinate-only key collapsed that pair to whichever entry the file listed
/// first, which silently stripped every native from 1.13–1.18.2.</para></summary>
public class LibraryDeduplicatorTests
{
    private static NativeLibrarySpec NativesFor(string classifierTemplate = "natives-${os}")
        => new()
        {
            Natives = new Dictionary<string, string>
            {
                ["linux"] = classifierTemplate.Replace("${os}", "linux", StringComparison.Ordinal),
                ["windows"] = classifierTemplate.Replace("${os}", "windows", StringComparison.Ordinal),
                ["osx"] = classifierTemplate.Replace("${os}", "macos", StringComparison.Ordinal),
            },
        };

    private static LibraryEntry Jar(string name) => new() { Name = name };

    private static LibraryEntry Natives(string name)
        => new() { Name = name, Natives = NativesFor() };

    // ===== The paired-coordinate shape (CRITICAL: dropped all natives for 1.13-1.18.2) =====

    [Fact]
    public void ByGroupArtifact_JarAndNativesSharingOneCoordinate_BothSurvive()
    {
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Jar("org.lwjgl:lwjgl-glfw:3.2.2"), 0),
            (Natives("org.lwjgl:lwjgl-glfw:3.2.2"), 0),
        ]);

        result.Should().HaveCount(2);
        result.Should().ContainSingle(l => l.Natives == null, "the classpath jar must survive");
        result.Should().ContainSingle(l => l.Natives != null, "the native payload must survive");
    }

    [Fact]
    public void ByGroupArtifact_NativesListedBeforeJar_BothStillSurvive()
    {
        // Order-independence matters: metadata files disagree on which entry comes first, and the
        // old key made the survivor depend on it.
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Natives("org.lwjgl:lwjgl-glfw:3.2.2"), 0),
            (Jar("org.lwjgl:lwjgl-glfw:3.2.2"), 0),
        ]);

        result.Should().HaveCount(2);
        result.Should().ContainSingle(l => l.Natives == null);
        result.Should().ContainSingle(l => l.Natives != null);
    }

    [Fact]
    public void ByFullCoordinate_JarAndNativesSharingOneCoordinate_BothSurvive()
    {
        var result = LibraryDeduplicator.DeduplicateByFullCoordinate(
        [
            (Jar("org.lwjgl:lwjgl-glfw:3.2.2"), 0),
            (Natives("org.lwjgl:lwjgl-glfw:3.2.2"), 0),
        ]);

        result.Should().HaveCount(2);
        result.Should().ContainSingle(l => l.Natives == null);
        result.Should().ContainSingle(l => l.Natives != null);
    }

    [Fact]
    public void ByGroupArtifact_FullLwjglModuleSet_KeepsOneJarAndOneNativePayloadPerModule()
    {
        // The org.lwjgl3 3.2.2 component, reduced to the 7 modules it actually ships. Each module
        // appears twice — jar + natives — exactly as in the published metadata.
        string[] modules =
        [
            "org.lwjgl:lwjgl",
            "org.lwjgl:lwjgl-jemalloc",
            "org.lwjgl:lwjgl-openal",
            "org.lwjgl:lwjgl-opengl",
            "org.lwjgl:lwjgl-glfw",
            "org.lwjgl:lwjgl-stb",
            "org.lwjgl:lwjgl-tinyfd",
        ];

        var input = new List<(LibraryEntry, int)>();
        foreach (var module in modules)
        {
            input.Add((Jar($"{module}:3.2.2"), 0));
            input.Add((Natives($"{module}:3.2.2"), 0));
        }

        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(input);

        result.Should().HaveCount(14);
        result.Count(l => l.Natives == null).Should().Be(7, "every module keeps its classpath jar");
        result.Count(l => l.Natives != null).Should().Be(7, "every module keeps its native payload");
    }

    // ===== Genuine duplicates still collapse =====

    [Fact]
    public void ByGroupArtifact_TwoJarsSameCoordinate_CollapseToOne()
    {
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Jar("org.ow2.asm:asm:9.2"), 0),
            (Jar("org.ow2.asm:asm:9.7"), 0),
        ]);

        result.Should().HaveCount(1);
        result[0].Name.Should().Be("org.ow2.asm:asm:9.7", "on an order tie the newer version wins");
    }

    [Fact]
    public void ByGroupArtifact_TwoNativePayloadsSameCoordinate_CollapseToOne()
    {
        // The natives key space dedups internally too — it is a separate key space, not a bypass.
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Natives("org.lwjgl:lwjgl:3.2.1"), 0),
            (Natives("org.lwjgl:lwjgl:3.2.2"), 0),
        ]);

        result.Should().HaveCount(1);
        result[0].Name.Should().Be("org.lwjgl:lwjgl:3.2.2");
        result[0].Natives.Should().NotBeNull();
    }

    [Fact]
    public void ByGroupArtifact_HigherComponentOrderWins_EvenWithLowerVersion()
    {
        // A loader component (higher order) deliberately pins an older asm; it must override the
        // game component's newer one.
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Jar("org.ow2.asm:asm:9.7"), 0),
            (Jar("org.ow2.asm:asm:9.2"), 10),
        ]);

        result.Should().HaveCount(1);
        result[0].Name.Should().Be("org.ow2.asm:asm:9.2");
    }

    [Fact]
    public void ByGroupArtifact_JarAndNativesFromDifferentComponents_DoNotContend()
    {
        // A loader overriding the jar must not delete the game component's natives.
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Jar("org.lwjgl:lwjgl:3.2.2"), 0),
            (Natives("org.lwjgl:lwjgl:3.2.2"), 0),
            (Jar("org.lwjgl:lwjgl:3.3.1"), 10),
        ]);

        result.Should().HaveCount(2);
        result.Single(l => l.Natives == null).Name.Should().Be("org.lwjgl:lwjgl:3.3.1");
        result.Single(l => l.Natives != null).Name.Should().Be("org.lwjgl:lwjgl:3.2.2");
    }

    [Fact]
    public void ByFullCoordinate_DifferentVersionsAllSurvive()
    {
        // Forge's processors pin exact srgutils versions; collapsing them breaks the processor that
        // asked for the dropped one.
        var result = LibraryDeduplicator.DeduplicateByFullCoordinate(
        [
            (Jar("net.minecraftforge:srgutils:0.4.3"), 0),
            (Jar("net.minecraftforge:srgutils:0.4.9"), 0),
            (Jar("net.minecraftforge:srgutils:0.5.6"), 0),
        ]);

        result.Should().HaveCount(3);
    }

    [Fact]
    public void ByGroupArtifact_DifferentClassifiers_AreDistinct()
    {
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Jar("net.minecraftforge:forge:1.20.1-47.2.0:universal"), 0),
            (Jar("net.minecraftforge:forge:1.20.1-47.2.0:installer"), 0),
        ]);

        result.Should().HaveCount(2);
    }

    [Fact]
    public void ByGroupArtifact_CoordinateWithoutArtifactSegment_IsDropped()
    {
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Jar("bogus"), 0),
            (Jar("org.ow2.asm:asm:9.7"), 0),
        ]);

        result.Should().ContainSingle().Which.Name.Should().Be("org.ow2.asm:asm:9.7");
    }

    [Fact]
    public void ByGroupArtifact_ResultIsOrderedByComponentOrder()
    {
        var result = LibraryDeduplicator.DeduplicateByGroupArtifact(
        [
            (Jar("z.loader:z:1"), 20),
            (Jar("a.game:a:1"), 0),
            (Jar("m.mid:m:1"), 10),
        ]);

        result.Select(l => l.Name).Should()
            .ContainInOrder("a.game:a:1", "m.mid:m:1", "z.loader:z:1");
    }

    // ===== The stacked-variant shape: rules narrow first, then dedup tie-breaks =====

    [Fact]
    public void RuleFilteredVariantStack_KeepsExactlyOneJarAndOneNativePayload()
    {
        // org.lwjgl3 3.2.2 publishes org.lwjgl:lwjgl four times over — the stock 3.2.2 plus three
        // platform-patched variants — each as a jar+natives pair. Rules pick the variant, dedup then
        // tie-breaks whatever survived. Running dedup first would pick a variant for the wrong
        // platform, so this asserts the composed behaviour, not dedup alone.
        var stack = new List<(LibraryEntry library, int componentOrder)>
        {
            (Stock("org.lwjgl:lwjgl:3.2.2", natives: false), 0),
            (Stock("org.lwjgl:lwjgl:3.2.2", natives: true), 0),
            (Gated("org.lwjgl:lwjgl:3.2.2-gman64.1", "linux-arm64", natives: false), 0),
            (Gated("org.lwjgl:lwjgl:3.2.2-gman64.1", "linux-arm64", natives: true), 0),
            (Gated("org.lwjgl:lwjgl:3.2.2-gman32.1", "linux-arm32", natives: false), 0),
            (Gated("org.lwjgl:lwjgl:3.2.2-gman32.1", "linux-arm32", natives: true), 0),
            (Gated("org.lwjgl:lwjgl:3.3.1-mmachina.1", "osx-arm64", natives: false), 0),
            (Gated("org.lwjgl:lwjgl:3.3.1-mmachina.1", "osx-arm64", natives: true), 0),
        };

        var linux = Narrow(stack, new EvaluationContext { OsName = "linux", OsArch = "x64" });
        linux.Should().HaveCount(2);
        linux.Should().OnlyContain(l => l.Name == "org.lwjgl:lwjgl:3.2.2");
        linux.Count(l => l.Natives != null).Should().Be(1);

        var appleSilicon = Narrow(stack, new EvaluationContext { OsName = "osx-arm64", OsArch = "arm64" });
        appleSilicon.Should().HaveCount(2);
        appleSilicon.Should().OnlyContain(l => l.Name == "org.lwjgl:lwjgl:3.3.1-mmachina.1");
        appleSilicon.Count(l => l.Natives != null).Should().Be(1);
    }

    private static IReadOnlyList<LibraryEntry> Narrow(
        IReadOnlyList<(LibraryEntry library, int componentOrder)> stack, EvaluationContext ctx)
    {
        var allowed = stack
            .Where(e => RulesEvaluator.IsAllowed(e.library.Rules, ctx))
            .ToList();
        return LibraryDeduplicator.DeduplicateByGroupArtifact(allowed);
    }

    /// <summary>The stock variant: allowed everywhere except the platforms a patched variant covers.</summary>
    private static LibraryEntry Stock(string name, bool natives) => new()
    {
        Name = name,
        Natives = natives ? NativesFor() : null,
        Rules =
        [
            new LaunchRule { Action = "allow" },
            new LaunchRule { Action = "disallow", OsName = "linux-arm32" },
            new LaunchRule { Action = "disallow", OsName = "linux-arm64" },
            new LaunchRule { Action = "disallow", OsName = "osx-arm64" },
        ],
    };

    /// <summary>A platform-patched variant: allowed on exactly one OS.</summary>
    private static LibraryEntry Gated(string name, string osName, bool natives) => new()
    {
        Name = name,
        Natives = natives ? NativesFor() : null,
        Rules = [new LaunchRule { Action = "allow", OsName = osName }],
    };
}
