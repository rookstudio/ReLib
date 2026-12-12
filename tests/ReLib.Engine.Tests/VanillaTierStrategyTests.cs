using FluentAssertions;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Launch.Tiers;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Tests;

/// <summary>Fabric-specific launch wiring lives at the tier boundary that already owns the
/// knot loaders: the Vanilla tier contributes -Dfabric.mappingPath from the meta-installed
/// intermediary library, so no launcher has to.</summary>
public class VanillaTierStrategyTests
{
    private static LaunchProfile Profile(
        string mainClass,
        bool withIntermediary = true,
        IReadOnlyList<string>? jvmArgs = null)
    {
        var libraries = new List<LibraryEntry>();
        if (withIntermediary)
            libraries.Add(LibraryEntry.FromMavenCoordinate("net.fabricmc:intermediary:1.20.1"));

        return new LaunchProfile
        {
            MainClass = mainClass,
            Tier = LaunchTier.Vanilla,
            JvmArguments = jvmArgs ?? ["-Xmx2G"],
            GameArguments = [],
            Libraries = libraries,
            ModuleLibraries = [],
            Traits = new HashSet<string>(),
        };
    }

    private static PlaceholderContext Context(string librariesDir)
        => new()
        {
            Player = new PlayerPlaceholders { Name = "Player1" },
            Version = new VersionPlaceholders { Name = "1.20.1" },
            GamePaths = new GamePathsPlaceholders
            {
                GameDirectory = "/games",
                AssetsRoot = "/games/assets",
                AssetsIndexName = "12",
                NativesDirectory = "/games/natives",
                LibraryDirectory = librariesDir,
            },
            Runtime = new RuntimePlaceholders(),
        };

    [Fact]
    public void Assemble_LocalLibraryUsesItsExactPath()
    {
        var profile = new LaunchProfile
        {
            MainClass = "net.minecraft.client.main.Main",
            Tier = LaunchTier.Vanilla,
            JvmArguments = [],
            GameArguments = [],
            Libraries =
            [
                new LibraryEntry
                {
                    Name = "com.rook.local:patch:sha256-test",
                    LocalPath = "/instances/demo/patches/patch.jar",
                },
            ],
            ModuleLibraries = [],
            Traits = new HashSet<string>(),
        };

        var invocation = new VanillaTierStrategy().Assemble(
            profile, Context("/games/libraries"), [], []);

        invocation.Classpath.Should().Contain("/instances/demo/patches/patch.jar");
        invocation.Classpath.Should().NotContain("com/rook/local");
    }

    [Fact]
    public void Assemble_StandaloneNativeClassifiers_StayOffClasspath()
    {
        var profile = new LaunchProfile
        {
            MainClass = "net.minecraft.client.main.Main",
            Tier = LaunchTier.Vanilla,
            JvmArguments = [],
            GameArguments = [],
            Libraries =
            [
                LibraryEntry.FromDirectUrl("org.lwjgl:lwjgl:3.3.3", "https://example.invalid/lwjgl.jar"),
                new LibraryEntry { Name = "org.lwjgl:lwjgl:3.3.3:natives-linux" },
                new LibraryEntry { Name = "org.lwjgl:lwjgl-natives-linux:3.3.3" },
            ],
            ModuleLibraries = [],
            Traits = new HashSet<string>(),
        };

        var invocation = new VanillaTierStrategy().Assemble(
            profile, Context("/games/libraries"), [], []);

        invocation.Classpath.Should().Contain("lwjgl-3.3.3.jar");
        invocation.Classpath.Should().NotContain("natives-linux");
    }

    [Fact]
    public void Assemble_FabricMainClass_AddsMappingPathArg()
    {
        var libsDir = Path.Combine(Path.GetTempPath(), $"fabric-map-test-{Guid.NewGuid():N}");
        var mappingPath = Path.Combine(libsDir, "net", "fabricmc", "intermediary", "1.20.1",
            "intermediary-1.20.1.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(mappingPath)!);
        File.WriteAllText(mappingPath, "tiny");

        try
        {
            var invocation = new VanillaTierStrategy().Assemble(
                Profile("net.fabricmc.loader.impl.launch.knot.KnotClient"),
                Context(libsDir),
                ["-Xmx2G"],
                []);

            invocation.JvmArguments.Should().Contain($"-Dfabric.mappingPath={mappingPath}");
        }
        finally
        {
            Directory.Delete(libsDir, recursive: true);
        }
    }

    [Fact]
    public void Assemble_QuiltMainClass_AddsMappingPathArg()
    {
        var libsDir = Path.Combine(Path.GetTempPath(), $"quilt-map-test-{Guid.NewGuid():N}");
        var mappingPath = Path.Combine(libsDir, "net", "fabricmc", "intermediary", "1.20.1",
            "intermediary-1.20.1.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(mappingPath)!);
        File.WriteAllText(mappingPath, "tiny");

        try
        {
            // Quilt is a Fabric-loader fork: same net.fabricmc:intermediary mapping, its own
            // org.quiltmc knot main class. The tier boundary owns the mapping for both.
            var invocation = new VanillaTierStrategy().Assemble(
                Profile("org.quiltmc.loader.impl.launch.knot.KnotClient"),
                Context(libsDir),
                ["-Xmx2G"],
                []);

            invocation.JvmArguments.Should().Contain($"-Dfabric.mappingPath={mappingPath}");
        }
        finally
        {
            Directory.Delete(libsDir, recursive: true);
        }
    }

    [Fact]
    public void Assemble_VanillaMainClass_AddsNoMappingArg()
    {
        var invocation = new VanillaTierStrategy().Assemble(
            Profile("net.minecraft.client.main.Main"),
            Context("/games/libraries"),
            ["-Xmx2G"],
            []);

        invocation.JvmArguments.Should().NotContain(a => a.Contains("fabric.mappingPath"));
    }

    [Fact]
    public void Assemble_FabricWithoutIntermediaryLibrary_AddsNoMappingArg()
    {
        var invocation = new VanillaTierStrategy().Assemble(
            Profile("net.fabricmc.loader.impl.launch.knot.KnotClient", withIntermediary: false),
            Context("/games/libraries"),
            ["-Xmx2G"],
            []);

        invocation.JvmArguments.Should().NotContain(a => a.Contains("fabric.mappingPath"));
    }

    [Fact]
    public void Assemble_FabricWithUserMappingArg_DoesNotDuplicate()
    {
        var libsDir = Path.Combine(Path.GetTempPath(), $"fabric-map-test-{Guid.NewGuid():N}");
        var mappingPath = Path.Combine(libsDir, "net", "fabricmc", "intermediary", "1.20.1",
            "intermediary-1.20.1.jar");
        Directory.CreateDirectory(Path.GetDirectoryName(mappingPath)!);
        File.WriteAllText(mappingPath, "tiny");

        try
        {
            var invocation = new VanillaTierStrategy().Assemble(
                Profile("net.fabricmc.loader.impl.launch.knot.KnotClient",
                    jvmArgs: ["-Dfabric.mappingPath=/custom/mappings.jar"]),
                Context(libsDir),
                ["-Xmx2G", "-Dfabric.mappingPath=/custom/mappings.jar"],
                []);

            invocation.JvmArguments.Should()
                .ContainSingle(a => a.Contains("fabric.mappingPath"))
                .Which.Should().Be("-Dfabric.mappingPath=/custom/mappings.jar");
        }
        finally
        {
            Directory.Delete(libsDir, recursive: true);
        }
    }
}
