using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Installer;
using ReLib.Engine.Launch;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.TestKit.Builders;

namespace ReLib.Engine.Tests;

/// <summary>The pure install description: the same enumeration ExtractAsync runs, relativised into
/// an <see cref="InstallPlan"/> a caller can transcribe into its own effect system.</summary>
public class GameFileExtractorDescribeTests
{
    private const string ModernIndex = """
        {"objects": {
          "icons/icon_16x16.png": {"hash": "5ff04807c356f1beed0b86ccf659b44b9983e3fa", "size": 781}
        }}
        """;

    private const string VirtualIndex = """
        {"virtual": true, "objects": {
          "lang/en_US.lang": {"hash": "1111111111111111111111111111111111111111", "size": 4},
          "sound/cave.ogg": {"hash": "2222222222222222222222222222222222222222", "size": 4}
        }}
        """;

    [Fact]
    public async Task Describes_libraries_client_and_assets_as_relative_paths()
    {
        using var tmp = new TempDir();
        var gameDir = tmp.Path;
        var assetsDir = Path.Combine(gameDir, "assets");
        var (id, sha1) = CacheIndex(assetsDir, "1.20.4", ModernIndex);

        var profile = new LaunchProfileBuilder()
            .WithLibraries(LibraryEntry.FromDirectUrl(
                "com.example:lib:1.0", "https://example.com/lib.jar",
                sha1: new string('a', 40), size: 123))
            .WithAssetEntry(AssetIndex(id, sha1))
            .Build() with
        {
            ClientJarUrl = "https://example.com/client.jar",
            ClientJarSha1 = new string('c', 40),
            ClientJarSize = 456,
        };

        var plan = await Describe(profile, "1.20.4", gameDir, assetsDir);

        var byPath = plan.Files.ToDictionary(f => f.RelativePath);
        byPath.Keys.Should().Contain("libraries/com/example/lib/1.0/lib-1.0.jar");
        byPath.Keys.Should().Contain("1.20.4.jar");
        byPath.Keys.Should().Contain("assets/indexes/1.20.4.json");
        byPath.Keys.Should().Contain("assets/objects/5f/5ff04807c356f1beed0b86ccf659b44b9983e3fa");

        var lib = byPath["libraries/com/example/lib/1.0/lib-1.0.jar"];
        lib.Url.Should().Be("https://example.com/lib.jar");
        lib.Digest.Should().Be(new string('a', 40));
        lib.DigestAlgorithm.Should().Be(FileHashAlgorithm.Sha1);
        lib.Size.Should().Be(123);

        byPath["1.20.4.jar"].Digest.Should().Be(new string('c', 40));
        byPath["assets/objects/5f/5ff04807c356f1beed0b86ccf659b44b9983e3fa"].Url
            .Should().Be("https://resources.download.minecraft.net/5f/5ff04807c356f1beed0b86ccf659b44b9983e3fa");

        // A modern hash-based layout needs no legacy materialisation.
        plan.LegacyAssets.Should().BeNull();
    }

    [Fact]
    public async Task Describes_the_legacy_virtual_materialisation()
    {
        using var tmp = new TempDir();
        var gameDir = tmp.Path;
        var assetsDir = Path.Combine(gameDir, "assets");
        var (id, sha1) = CacheIndex(assetsDir, "legacy", VirtualIndex);

        var profile = new LaunchProfileBuilder()
            .WithAssetEntry(AssetIndex(id, sha1))
            .Build();

        var plan = await Describe(profile, "1.6.4", gameDir, assetsDir);

        plan.LegacyAssets.Should().NotBeNull();
        plan.LegacyAssets!.Layout.Should().Be(AssetLayout.Virtual);
        plan.LegacyAssets.DestinationRelativePath.Should().Be("assets/virtual/legacy");
        plan.LegacyAssets.Objects.Should().HaveCount(2);
        plan.LegacyAssets.Objects.Should().Contain(o =>
            o.Name == "lang/en_US.lang"
            && o.ObjectHash == "1111111111111111111111111111111111111111");
    }

    [Fact]
    public async Task Describes_a_native_classifier_jar_as_a_download_and_an_extract_source()
    {
        using var tmp = new TempDir();
        var gameDir = tmp.Path;
        var assetsDir = Path.Combine(gameDir, "assets");

        var native = new LibraryEntry
        {
            Name = "org.lwjgl:lwjgl:3.3.1",
            Url = "https://example.com/lwjgl.jar",
            Sha1 = new string('b', 40),
            Size = 10,
            MavenBaseUrl = MavenRepositories.LibrariesMinecraftNet,
            Natives = new NativeLibrarySpec
            {
                Natives = new Dictionary<string, string>
                {
                    ["linux"] = "natives-linux",
                    ["windows"] = "natives-windows",
                    ["osx"] = "natives-macos",
                },
            },
            Classifiers = new Dictionary<string, ClassifierEntry>
            {
                ["natives-linux"] = new()
                {
                    Url = "https://example.com/lwjgl-natives-linux.jar",
                    Sha1 = new string('d', 40),
                    Size = 20,
                },
            },
            ExtractExcludes = ["META-INF/"],
        };

        var profile = new LaunchProfileBuilder().WithLibraries(native).Build();

        var plan = await Describe(profile, "1.20.4", gameDir, assetsDir);

        // The classifier jar is both a download and an extract source; the two must name one file.
        plan.Natives.Should().ContainSingle();
        var source = plan.Natives.Single();
        source.RelativePath.Should().StartWith("libraries/org/lwjgl/lwjgl/3.3.1/");
        source.RelativePath.Should().Contain("natives-");
        source.ExtractExcludes.Should().Equal("META-INF/");
        plan.Files.Select(f => f.RelativePath).Should().Contain(source.RelativePath);
    }

    [Fact]
    public async Task Describes_a_modern_standalone_native_classifier()
    {
        using var tmp = new TempDir();
        var gameDir = tmp.Path;
        var assetsDir = Path.Combine(gameDir, "assets");
        var nativeName = $"org.lwjgl:lwjgl:3.3.3:{NativeClassifierSelection.ExpectedClassifier()}";

        var profile = new LaunchProfileBuilder()
            .WithLibraries(
                new LibraryEntry
                {
                    Name = nativeName,
                    Url = "https://example.com/lwjgl-natives.jar",
                    Sha1 = new string('e', 40),
                    Size = 30,
                })
            .Build();

        var plan = await Describe(profile, "1.21.1", gameDir, assetsDir);

        plan.Natives.Should().ContainSingle();
        var source = plan.Natives.Single();
        source.RelativePath.Should().Contain("natives-");
        source.Digest.Should().Be(new string('e', 40));
        source.DigestAlgorithm.Should().Be(FileHashAlgorithm.Sha1);
        plan.Files.Select(file => file.RelativePath).Should().Contain(source.RelativePath);
    }

    [Fact]
    public async Task Describes_installer_processors_without_downloading_their_jars()
    {
        using var tmp = new TempDir();
        var gameDir = tmp.Path;
        var assetsDir = Path.Combine(gameDir, "assets");
        var installer = new InstallerProfile
        {
            Id = "net.minecraftforge:1.20.1-47.4.10",
            InstallerJar = LibraryEntry.FromDirectUrl(
                "net.minecraftforge:forge:1.20.1-47.4.10:installer",
                "https://example.com/installer.jar",
                sha1: new string('a', 40)),
            Data = new Dictionary<string, InstallerDataValue>(StringComparer.Ordinal)
            {
                ["PATCHED"] = new() { Client = "[net.minecraftforge:forge:1.20.1-47.4.10:client]" },
                ["BINPATCH"] = new() { Client = "/data/client.lzma" },
                ["LITERAL"] = new() { Client = "'literal-value'" },
            },
            Processors =
            [
                new InstallerProcessor
                {
                    Jar = "net.minecraftforge:installertools:1.4.1",
                    Classpath = ["com.google:gson:2.10.1"],
                    Arguments =
                    [
                        "--root", "{ROOT}",
                        "--bin", "{BINPATCH}",
                        "--literal", "{LITERAL}",
                        "--out", "{PATCHED}",
                    ],
                    Outputs = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["{PATCHED}"] = "'" + new string('b', 40) + "'",
                    },
                },
            ],
        };
        var profile = new LaunchProfileBuilder().Build() with
        {
            Installer = installer,
            RequiresInstallerProcessing = true,
        };

        var plan = await Describe(profile, "1.20.1", gameDir, assetsDir);

        plan.Installer.Should().NotBeNull();
        var processing = plan.Installer!;
        processing.InstallerJarPath.Should().Be(Path.Combine(
            gameDir, "libraries", "net", "minecraftforge", "forge",
            "1.20.1-47.4.10", "forge-1.20.1-47.4.10-installer.jar"));
        processing.WorkingDirectory.Should().Be(gameDir);
        processing.PatchedClientPath.Should().Be(Path.Combine(
            gameDir, "libraries", "net", "minecraftforge", "forge",
            "1.20.1-47.4.10", "forge-1.20.1-47.4.10-client.jar"));
        processing.MarkerPath.Should().Contain(Path.Combine(".relib", "installer"));
        processing.DataFiles.Should().ContainSingle()
            .Which.DestinationPath.Should().EndWith(Path.Combine("data", "client.lzma"));

        var processor = processing.Processors.Should().ContainSingle().Subject;
        processor.Name.Should().Be("net.minecraftforge:installertools:1.4.1");
        processor.MainClass.Should().BeNull("the describe path must not download processor JARs");
        processor.Classpath.Should().HaveCount(2);
        processor.Classpath[0].Should().Be(processor.JarPath);
        processor.Arguments.Should().Contain(gameDir);
        processor.Arguments.Should().Contain("literal-value");
        processor.Arguments.Should().Contain(processing.PatchedClientPath);
        processor.Outputs.Should().ContainSingle()
            .Which.Sha1.Should().Be(new string('b', 40));
    }

    private static async Task<InstallPlan> Describe(
        LaunchProfile profile, string version, string gameDir, string assetsDir)
    {
        var extractor = new GameFileExtractor();
        var paths = new PathsConfig
        {
            GameDirectory = gameDir,
            AssetsDirectory = assetsDir,
            LibrariesDirectory = Path.Combine(gameDir, "libraries"),
        };
        // The asset index is pre-cached on disk (see CacheIndex), so no request is made; a throwing
        // client proves the describe path does not reach the network when the index is present.
        using var http = new HttpClient(new ThrowingHandler());
        return await extractor.DescribeInstallAsync(profile, version, paths, http, ct: CancellationToken.None);
    }

    private static (string Id, string Sha1) CacheIndex(string assetsDir, string id, string json)
    {
        var indexesDir = Path.Combine(assetsDir, "indexes");
        Directory.CreateDirectory(indexesDir);
        File.WriteAllText(Path.Combine(indexesDir, $"{id}.json"), json);
        var sha1 = Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(json)));
        return (id, sha1);
    }

    private static AssetEntry AssetIndex(string id, string sha1) => new()
    {
        Id = id,
        Sha1 = sha1,
        Size = 0,
        TotalSize = 0,
        Url = $"https://example.com/indexes/{id}.json",
    };

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "relib-describe-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); } catch { /* best effort */ }
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new InvalidOperationException(
                $"DescribeInstallAsync should not fetch when the index is cached; got {request.RequestUri}");
    }
}
