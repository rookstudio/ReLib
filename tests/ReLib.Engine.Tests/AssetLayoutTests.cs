using FluentAssertions;
using ReLib.Engine.Installer;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Tests;

/// <summary>Where legacy assets have to land, and that they actually land there.
///
/// <para>Pre-1.8 clients cannot read the hash-based <c>objects/</c> tree. Mojang says which
/// alternative layout applies with a flag in the asset index — verified against live metadata:
/// index <c>pre-1.6</c> (1.5.2 and earlier) carries <c>"map_to_resources": true</c> and wants
/// <c>&lt;gameDir&gt;/resources/</c>; index <c>legacy</c> (1.6–1.7.2) carries <c>"virtual": true</c>
/// and wants <c>assets/virtual/&lt;index-id&gt;/</c>; 1.7.10 onward carries neither.</para></summary>
public class AssetLayoutTests
{
    private const string VirtualIndex = """
        {"virtual": true, "objects": {
          "lang/en_US.lang": {"hash": "1111111111111111111111111111111111111111", "size": 4},
          "sound/ambient/cave/cave1.ogg": {"hash": "2222222222222222222222222222222222222222", "size": 4}
        }}
        """;

    private const string MapToResourcesIndex = """
        {"map_to_resources": true, "objects": {
          "newsound/ambient/cave/cave1.ogg": {"hash": "3333333333333333333333333333333333333333", "size": 4},
          "pack.mcmeta": {"hash": "4444444444444444444444444444444444444444", "size": 4}
        }}
        """;

    private const string ModernIndex = """
        {"objects": {
          "icons/icon_16x16.png": {"hash": "5555555555555555555555555555555555555555", "size": 4}
        }}
        """;

    // ===== Layout detection =====

    [Theory]
    [InlineData("legacy", AssetLayout.Virtual)]
    [InlineData("pre-1.6", AssetLayout.MapToResources)]
    [InlineData("1.20.1", AssetLayout.Hashed)]
    public void Resolve_NoIndexFileOnDisk_FallsBackToTheId(string id, AssetLayout expected)
    {
        using var tmp = new TempDir();
        AssetLayoutResolver.Resolve(Assets(tmp), id).Should().Be(expected);
    }

    [Theory]
    // The flags, not the id, are the metadata's own statement — a third-party index that names
    // itself anything at all still gets the layout it asked for.
    [InlineData(VirtualIndex, AssetLayout.Virtual)]
    [InlineData(MapToResourcesIndex, AssetLayout.MapToResources)]
    [InlineData(ModernIndex, AssetLayout.Hashed)]
    public void Resolve_FlagsInTheIndexFile_WinOverTheId(string indexJson, AssetLayout expected)
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "custom-id", indexJson);

        AssetLayoutResolver.Resolve(Assets(tmp), "custom-id").Should().Be(expected);
    }

    [Fact]
    public void Resolve_FlagExplicitlyFalse_IsTheModernLayout()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "custom-id", """{"virtual": false, "objects": {}}""");

        AssetLayoutResolver.Resolve(Assets(tmp), "custom-id").Should().Be(AssetLayout.Hashed);
    }

    [Fact]
    public void Resolve_CorruptIndexFile_FallsBackToTheId()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "legacy", "{ not json");

        AssetLayoutResolver.Resolve(Assets(tmp), "legacy").Should().Be(AssetLayout.Virtual);
    }

    [Fact]
    public void Resolve_NoIndexId_IsTheModernLayout()
    {
        using var tmp = new TempDir();
        AssetLayoutResolver.Resolve(Assets(tmp), null).Should().Be(AssetLayout.Hashed);
    }

    // ===== Destination paths =====

    [Fact]
    public void AssetsRootFor_VirtualLayout_IsKeyedByIndexIdNotVersion()
    {
        AssetLayoutResolver.AssetsRootFor(AssetLayout.Virtual, "/mc/assets", "/mc", "legacy")
            .Should().Be(Path.Combine("/mc/assets", "virtual", "legacy"),
                "the object list is a pure function of the index, so every version sharing an "
                + "index shares one materialised tree");
    }

    [Fact]
    public void AssetsRootFor_MapToResourcesLayout_IsTheGameDirResourcesFolder()
        => AssetLayoutResolver.AssetsRootFor(AssetLayout.MapToResources, "/mc/assets", "/mc", "pre-1.6")
            .Should().Be(Path.Combine("/mc", "resources"));

    [Fact]
    public void AssetsRootFor_ModernLayout_IsTheAssetsRootItself()
        => AssetLayoutResolver.AssetsRootFor(AssetLayout.Hashed, "/mc/assets", "/mc", "1.20.1")
            .Should().Be("/mc/assets");

    // ===== Materialisation =====

    [Fact]
    public async Task MaterializeLegacyAssets_VirtualIndex_CopiesObjectsUnderTheirOriginalNames()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "legacy", VirtualIndex);
        WriteObject(tmp, "1111111111111111111111111111111111111111", "lang");
        WriteObject(tmp, "2222222222222222222222222222222222222222", "ogg!");

        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), "legacy", tmp.Path);

        var root = Path.Combine(Assets(tmp), "virtual", "legacy");
        File.ReadAllText(Path.Combine(root, "lang", "en_US.lang")).Should().Be("lang");
        File.ReadAllText(Path.Combine(root, "sound", "ambient", "cave", "cave1.ogg")).Should().Be("ogg!");
    }

    [Fact]
    public async Task MaterializeLegacyAssets_MapToResourcesIndex_CopiesIntoTheGameDirResources()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "pre-1.6", MapToResourcesIndex);
        WriteObject(tmp, "3333333333333333333333333333333333333333", "ogg!");
        WriteObject(tmp, "4444444444444444444444444444444444444444", "meta");

        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), "pre-1.6", tmp.Path);

        var resources = Path.Combine(tmp.Path, "resources");
        File.ReadAllText(Path.Combine(resources, "newsound", "ambient", "cave", "cave1.ogg"))
            .Should().Be("ogg!", "1.5.2 and earlier look for resources/ in the game directory");
        File.ReadAllText(Path.Combine(resources, "pack.mcmeta")).Should().Be("meta");
        Directory.Exists(Path.Combine(Assets(tmp), "virtual")).Should().BeFalse(
            "a map_to_resources index has nothing to do with the virtual tree");
    }

    [Fact]
    public async Task MaterializeLegacyAssets_ModernIndex_CopiesNothing()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "1.20.1", ModernIndex);
        WriteObject(tmp, "5555555555555555555555555555555555555555", "png!");

        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), "1.20.1", tmp.Path);

        Directory.Exists(Path.Combine(Assets(tmp), "virtual")).Should().BeFalse();
        Directory.Exists(Path.Combine(tmp.Path, "resources")).Should().BeFalse();
    }

    /// <summary>The destination the copy uses and the directory the game is handed have to be the
    /// same path — a mismatch is a silent "no sounds" bug, so it gets its own assertion.</summary>
    [Theory]
    [InlineData("legacy", VirtualIndex, "lang/en_US.lang", "1111111111111111111111111111111111111111")]
    [InlineData("pre-1.6", MapToResourcesIndex, "pack.mcmeta", "4444444444444444444444444444444444444444")]
    public async Task MaterializeLegacyAssets_WritesUnderTheResolvedAssetsRoot(
        string id, string indexJson, string key, string hash)
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, id, indexJson);
        WriteObject(tmp, hash, "data");

        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), id, tmp.Path);

        var layout = AssetLayoutResolver.Resolve(Assets(tmp), id);
        var assetsRoot = AssetLayoutResolver.AssetsRootFor(layout, Assets(tmp), tmp.Path, id);

        File.Exists(Path.Combine(assetsRoot, key.Replace('/', Path.DirectorySeparatorChar)))
            .Should().BeTrue();
    }

    [Fact]
    public async Task MaterializeLegacyAssets_TwoVersionsSharingAnIndex_ShareOneTree()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "legacy", VirtualIndex);
        WriteObject(tmp, "1111111111111111111111111111111111111111", "lang");
        WriteObject(tmp, "2222222222222222222222222222222222222222", "ogg!");

        // 1.6.4 and 1.7.2 both declare assetIndex.id "legacy".
        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), "legacy", tmp.Path);
        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), "legacy", tmp.Path);

        Directory.GetDirectories(Path.Combine(Assets(tmp), "virtual"))
            .Select(Path.GetFileName)
            .Should().Equal(["legacy"], "no per-version copies of the same ~1100 files");
    }

    [Fact]
    public async Task MaterializeLegacyAssets_ObjectNotDownloaded_SkipsItAndKeepsGoing()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "legacy", VirtualIndex);
        // Only the first object exists on disk.
        WriteObject(tmp, "1111111111111111111111111111111111111111", "lang");

        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), "legacy", tmp.Path);

        var root = Path.Combine(Assets(tmp), "virtual", "legacy");
        File.Exists(Path.Combine(root, "lang", "en_US.lang")).Should().BeTrue();
        File.Exists(Path.Combine(root, "sound", "ambient", "cave", "cave1.ogg")).Should().BeFalse();
    }

    [Fact]
    public async Task MaterializeLegacyAssets_ExistingDestinationFile_IsLeftAlone()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "legacy", VirtualIndex);
        WriteObject(tmp, "1111111111111111111111111111111111111111", "lang");

        var target = Path.Combine(Assets(tmp), "virtual", "legacy", "lang", "en_US.lang");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllTextAsync(target, "mine");

        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), "legacy", tmp.Path);

        File.ReadAllText(target).Should().Be("mine");
    }

    [Fact]
    public async Task MaterializeLegacyAssets_NoObjectsDirectory_IsANoOp()
    {
        using var tmp = new TempDir();
        WriteIndex(tmp, "legacy", VirtualIndex);

        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), "legacy", tmp.Path);

        Directory.Exists(Path.Combine(Assets(tmp), "virtual")).Should().BeFalse();
    }

    [Fact]
    public async Task MaterializeLegacyAssets_NoIndexId_IsANoOp()
    {
        using var tmp = new TempDir();
        await GameFileExtractor.MaterializeLegacyAssetsAsync(Assets(tmp), null, tmp.Path);

        Directory.Exists(Path.Combine(Assets(tmp), "virtual")).Should().BeFalse();
    }

    // ===== Helpers =====

    private static string Assets(TempDir tmp) => Path.Combine(tmp.Path, "assets");

    private static void WriteIndex(TempDir tmp, string id, string json)
    {
        var indexes = Path.Combine(Assets(tmp), "indexes");
        Directory.CreateDirectory(indexes);
        File.WriteAllText(Path.Combine(indexes, $"{id}.json"), json);
    }

    private static void WriteObject(TempDir tmp, string hash, string content)
    {
        var dir = Path.Combine(Assets(tmp), "objects", hash[..2]);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, hash), content);
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"relayout-{Guid.NewGuid():N}");

        public TempDir() => Directory.CreateDirectory(Path);

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
        }
    }
}
