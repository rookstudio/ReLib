using FluentAssertions;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Installer;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Tests;

/// <summary>Regression tests for library → download-entry extraction.
/// <para>The shapes are transcribed from real metadata. The one that mattered most: LWJGL 2.9.x
/// publishes <c>lwjgl-platform</c> and <c>jinput-platform</c> as <em>native-only</em> artifacts — a
/// <c>natives</c> map and no main JAR at all. Skipping an entry whose main artifact has no URL
/// therefore dropped every native for 1.6–1.12.2, and the game died on
/// <c>UnsatisfiedLinkError</c>.</para></summary>
public class GameFileExtractorLibrariesTests
{
    private static readonly PathsConfig Paths = new() { LibrariesDirectory = "/tmp/relib-test/libraries" };

    /// <summary>A natives map covering every family, so the classifier resolves on any test host.</summary>
    private static NativeLibrarySpec AllPlatforms => new()
    {
        Natives = new Dictionary<string, string>
        {
            ["linux"] = "natives-linux",
            ["windows"] = "natives-windows",
            ["osx"] = "natives-osx",
        },
    };

    private static string HostClassifier =>
        GameFileExtractor.ResolveNativeClassifier(AllPlatforms.Natives)
        ?? throw new InvalidOperationException("test host resolved no classifier");

    // ===== Native-only entries (CRITICAL: no natives at all for 1.6-1.12.2) =====

    [Fact]
    public void LocalLibrary_IsNeverDescribedAsADownload()
    {
        var library = new LibraryEntry
        {
            Name = "com.rook.local:patch:sha256-test",
            LocalPath = "/instances/demo/patches/patch.jar",
        };

        GameFileExtractor.ExtractLibrarySet([library], Paths).Should().BeEmpty(
            "the jar is already on disk at its local path; a download would name an unpublished URL");
    }

    [Fact]
    public void NativeOnlyLibrary_WithNoMainArtifact_StillEmitsItsClassifierDownload()
    {
        // The real org.lwjgl.lwjgl:lwjgl-platform shape: downloads.classifiers only, no
        // downloads.artifact, so neither Url nor MavenBaseUrl is set and ResolveUrl returns null for
        // the main artifact. That null must suppress only the main artifact, not the entry.
        const string name = "org.lwjgl.lwjgl:lwjgl-platform:2.9.0";
        var library = new LibraryEntry
        {
            Name = name,
            Natives = AllPlatforms,
            ExtractExcludes = ["META-INF/"],
            Classifiers = new Dictionary<string, ClassifierEntry>
            {
                [HostClassifier] = new()
                {
                    Url = $"{MavenRepositories.LibrariesMinecraftNet}org/lwjgl/lwjgl/lwjgl-platform/2.9.0/lwjgl-platform-2.9.0-{HostClassifier}.jar",
                    Sha1 = "2ba5dcb11048147f1a74eff2deb192c001321f77",
                    Size = 569061,
                },
            },
        };

        var entries = GameFileExtractor.ExtractLibrarySet([library], Paths).ToList();

        entries.Should().ContainSingle("the classifier JAR is the whole download for this entry");
        entries[0].Name.Should().Be($"{name}:{HostClassifier}");
        entries[0].Url.Should().EndWith($"lwjgl-platform-2.9.0-{HostClassifier}.jar");
        entries[0].Hash.Should().Be("2ba5dcb11048147f1a74eff2deb192c001321f77");
        entries[0].Size.Should().Be(569061);
    }

    [Fact]
    public void NativeOnlyLibrary_WithNeitherClassifierMetadataNorBase_EmitsNothing()
    {
        // Nowhere to download from. Emitting a null URL would hand the installer a
        // NullReferenceException at request time.
        var library = new LibraryEntry
        {
            Name = "com.example:native-only:1.0",
            Natives = new NativeLibrarySpec
            {
                Natives = new Dictionary<string, string> { ["solaris"] = "natives-solaris" },
            },
        };

        GameFileExtractor.ExtractLibrarySet([library], Paths).Should().BeEmpty();
    }

    [Fact]
    public void NativeOnlyLibrary_WithNoBaseUrl_FallsBackToMojangRepository()
    {
        // A Type C entry records neither a direct URL nor a base. The legacy natives-* JARs live on
        // Mojang's repository, so that is the substitution — not the main artifact's own URL, which
        // points at a different file, and not a null URL, which the installer would NRE on.
        var library = new LibraryEntry
        {
            Name = "net.java.jinput:jinput-platform:2.0.5",
            Natives = AllPlatforms,
        };

        var entries = GameFileExtractor.ExtractLibrarySet([library], Paths).ToList();

        entries.Should().ContainSingle();
        entries[0].Url.Should().StartWith(MavenRepositories.LibrariesMinecraftNet);
        entries[0].Url.Should().EndWith($"jinput-platform-2.0.5-{HostClassifier}.jar");
    }

    [Fact]
    public void PairedLibrary_WithBothMainArtifactAndNatives_EmitsBoth()
    {
        // The LWJGL 3.1.x-3.2.x shape: one coordinate, a classpath JAR and a native payload.
        var library = new LibraryEntry
        {
            Name = "org.lwjgl:lwjgl:3.2.2",
            Url = "https://libraries.minecraft.net/org/lwjgl/lwjgl/3.2.2/lwjgl-3.2.2.jar",
            Sha1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            Size = 123,
            Natives = AllPlatforms,
        };

        var entries = GameFileExtractor.ExtractLibrarySet([library], Paths).ToList();

        entries.Should().HaveCount(2);
        entries.Should().ContainSingle(e => e.Name == "org.lwjgl:lwjgl:3.2.2")
            .Which.Url.Should().Be(library.Url);
        entries.Should().ContainSingle(e => e.Name == $"org.lwjgl:lwjgl:3.2.2:{HostClassifier}");
    }

    [Fact]
    public void NativeArtifact_DoesNotReuseTheMainArtifactUrlOrHash()
    {
        // Reusing either would download the wrong file, or verify the right file against the wrong
        // digest and fail every time.
        var library = new LibraryEntry
        {
            Name = "org.lwjgl:lwjgl:3.2.2",
            Url = "https://libraries.minecraft.net/org/lwjgl/lwjgl/3.2.2/lwjgl-3.2.2.jar",
            Sha1 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            Size = 123,
            Natives = AllPlatforms,
        };

        var native = GameFileExtractor.ExtractLibrarySet([library], Paths)
            .Single(e => e.Name.EndsWith(HostClassifier, StringComparison.Ordinal));

        native.Url.Should().NotBe(library.Url);
        native.Url.Should().EndWith($"lwjgl-3.2.2-{HostClassifier}.jar");
        native.Hash.Should().BeNull("no classifier hash is known, so verification is skipped");
        native.Path.Should().NotBe(
            GameFileExtractor.ExtractLibrarySet([library], Paths).First().Path);
    }

    [Fact]
    public void ClassifierMetadata_WhenPresent_SuppliesUrlHashAndSize()
    {
        var library = new LibraryEntry
        {
            Name = "org.lwjgl:lwjgl:3.2.2",
            Url = "https://libraries.minecraft.net/org/lwjgl/lwjgl/3.2.2/lwjgl-3.2.2.jar",
            Natives = AllPlatforms,
            Classifiers = new Dictionary<string, ClassifierEntry>
            {
                [HostClassifier] = new()
                {
                    Url = "https://example.invalid/from-metadata.jar",
                    Sha1 = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
                    Size = 999,
                },
            },
        };

        var native = GameFileExtractor.ExtractLibrarySet([library], Paths)
            .Single(e => e.Name.EndsWith(HostClassifier, StringComparison.Ordinal));

        native.Url.Should().Be("https://example.invalid/from-metadata.jar");
        native.Hash.Should().Be("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        native.Size.Should().Be(999);
    }

    [Fact]
    public void NativesMap_WithNoEntryForThisPlatform_EmitsOnlyTheMainArtifact()
    {
        var library = new LibraryEntry
        {
            Name = "com.example:thing:1.0",
            Url = "https://example.invalid/thing-1.0.jar",
            Natives = new NativeLibrarySpec
            {
                Natives = new Dictionary<string, string> { ["solaris"] = "natives-solaris" },
            },
        };

        var entries = GameFileExtractor.ExtractLibrarySet([library], Paths).ToList();

        entries.Should().ContainSingle().Which.Name.Should().Be("com.example:thing:1.0");
    }

    [Fact]
    public void PlainLibrary_EmitsOneEntryWithItsHashAndSize()
    {
        var library = new LibraryEntry
        {
            Name = "org.ow2.asm:asm:9.7",
            Url = "https://example.invalid/asm-9.7.jar",
            Sha1 = "cccccccccccccccccccccccccccccccccccccccc",
            Size = 42,
        };

        var entries = GameFileExtractor.ExtractLibrarySet([library], Paths).ToList();

        entries.Should().ContainSingle();
        entries[0].Url.Should().Be("https://example.invalid/asm-9.7.jar");
        entries[0].Hash.Should().Be("cccccccccccccccccccccccccccccccccccccccc");
        entries[0].Size.Should().Be(42);
    }

    [Fact]
    public void FallbackBaseUrls_EmitAdditionalEntriesForTheSamePath()
    {
        var library = new LibraryEntry
        {
            Name = "com.example:thing:1.0",
            MavenBaseUrl = "https://primary.invalid/maven/",
            FallbackBaseUrls = ["https://mirror.invalid/maven/"],
        };

        var entries = GameFileExtractor.ExtractLibrarySet([library], Paths).ToList();

        entries.Should().ContainSingle("an alternate repository is the same target, not a second file");
        entries[0].Url.Should().Be("https://primary.invalid/maven/com/example/thing/1.0/thing-1.0.jar");
        entries[0].FallbackUrls.Should().ContainSingle()
            .Which.Should().Be("https://mirror.invalid/maven/com/example/thing/1.0/thing-1.0.jar");
    }

    // ===== Classifier resolution =====

    [Theory]
    // The arch-qualified key wins where the metadata has one …
    [InlineData("linux-arm64", "natives-linux-arm64")]
    [InlineData("osx-arm64", "natives-osx-arm64")]
    // … and the family key is the fallback, which is what lets an ARM machine run an x86_64 build
    // under emulation rather than resolve no classifier and ship no natives at all.
    [InlineData("linux", "natives-linux")]
    [InlineData("linux-riscv64", "natives-linux")]
    [InlineData("windows-arm64", "natives-windows")]
    [InlineData("osx", "natives-macos")]
    public void ResolveNativeClassifier_PrefersArchQualifiedKeyThenFamily(string osName, string expected)
    {
        var natives = new Dictionary<string, string>
        {
            ["linux"] = "natives-linux",
            ["linux-arm64"] = "natives-linux-arm64",
            ["windows"] = "natives-windows",
            ["osx"] = "natives-macos",
            ["osx-arm64"] = "natives-osx-arm64",
        };

        GameFileExtractor.ResolveNativeClassifier(natives, osName).Should().Be(expected);
    }

    [Fact]
    public void ResolveNativeClassifier_NoKeyForFamily_ReturnsNull()
    {
        var natives = new Dictionary<string, string> { ["windows"] = "natives-windows" };

        GameFileExtractor.ResolveNativeClassifier(natives, "linux-arm64").Should().BeNull();
        GameFileExtractor.ResolveNativeClassifier(natives, "linux").Should().BeNull();
    }

    [Fact]
    public void ResolveNativeClassifier_SubstitutesArchPlaceholder()
    {
        var natives = new Dictionary<string, string> { ["windows"] = "natives-windows-${arch}" };
        var expected = Environment.Is64BitOperatingSystem ? "natives-windows-64" : "natives-windows-32";

        GameFileExtractor.ResolveNativeClassifier(natives, "windows").Should().Be(expected);
    }

    [Fact]
    public void ResolveNativeClassifier_EmptyOrNullMap_ReturnsNull()
    {
        GameFileExtractor.ResolveNativeClassifier(null, "linux").Should().BeNull();
        GameFileExtractor.ResolveNativeClassifier(
            new Dictionary<string, string>(), "linux").Should().BeNull();
    }

    // ===== Digest algorithm labelling =====

    [Fact]
    public void Library_WithASha1_LabelsTheEntryAsSha1()
    {
        var library = new LibraryEntry
        {
            Name = "com.google.guava:guava:32.1.2-jre",
            Url = "https://libraries.minecraft.net/com/google/guava/guava/32.1.2-jre/guava-32.1.2-jre.jar",
            Sha1 = new string('1', 40),
            Sha256 = new string('2', 64),
        };
        var profile = new LaunchProfile { MainClass = "M", Libraries = [library] };

        var entry = GameFileExtractor.ExtractLibraries(profile, Paths).Should().ContainSingle().Subject;

        // SHA-1 wins when both are published: it is what Mojang's own manifests carry.
        entry.Hash.Should().Be(new string('1', 40));
        entry.HashAlgorithm.Should().Be(FileHashAlgorithm.Sha1);
    }

    [Fact]
    public void Library_WithOnlyASha256_LabelsTheEntryAsSha256()
    {
        // Falling back to the SHA-256 while leaving the entry labelled SHA-1 made the installer
        // hash the file with SHA-1, compare 40 hex characters against 64, never match, re-download
        // on every launch and finally throw a mismatch it could never satisfy.
        var library = new LibraryEntry
        {
            Name = "org.example:sha256-only:1.0",
            Url = "https://example.invalid/org/example/sha256-only/1.0/sha256-only-1.0.jar",
            Sha256 = new string('2', 64),
        };
        var profile = new LaunchProfile { MainClass = "M", Libraries = [library] };

        var entry = GameFileExtractor.ExtractLibraries(profile, Paths).Should().ContainSingle().Subject;

        entry.Hash.Should().Be(new string('2', 64));
        entry.HashAlgorithm.Should().Be(FileHashAlgorithm.Sha256);
    }
}
