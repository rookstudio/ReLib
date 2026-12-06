using System.IO.Compression;
using System.Text;
using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Importers;

namespace ReLib.Mods.Import.Tests;

/// <summary>The CurseForge pack side of the one implementation: the manifest names files only by
/// project/file ids, so the injected resolver is the sole network seam. The inspector must place
/// each resolved file by class id, refuse a withheld or unprovable download, and stage overrides
/// from local bytes under the manifest's own override root.</summary>
public sealed class CurseForgePackInspectionTests
{
    private const string Manifest = """
        {
          "manifestType": "minecraftModpack",
          "manifestVersion": 1,
          "name": "CF Pack",
          "version": "1.2.3",
          "minecraft": {
            "version": "1.20.1",
            "modLoaders": [ { "id": "forge-47.2.0", "primary": true } ]
          },
          "files": [ { "projectID": 238222, "fileID": 111, "required": true } ],
          "overrides": "overrides"
        }
        """;

    [Fact]
    public async Task Inspect_PlacesFilesByClassAndStagesOverrides()
    {
        var pack = CreatePack(
            Manifest,
            ("overrides/config/value.txt", "setting=true"));
        var resolver = new Resolver((238222, 111, File("jei.jar", classId: 6)));

        var inspection = await CurseForgePackInspector.InspectAsync(pack, resolver);

        inspection.Should().NotBeNull();
        inspection!.Format.Should().Be(ImportPackFormat.CurseForge);
        inspection.Name.Should().Be("CF Pack");
        inspection.VersionId.Should().Be("1.2.3");
        inspection.Roots.Select(root => (root.Uid, root.Version)).Should().Equal(
            ("net.minecraft", "1.20.1"), ("net.minecraftforge", "47.2.0"));
        var download = inspection.Files.Should().ContainSingle().Subject;
        download.Path.Should().Be("mods/jei.jar");
        download.ProviderProjectId.Should().Be("238222");
        download.ProviderVersionId.Should().Be("111");
        download.Size.Should().Be(10);
        download.Hashes.Sha1.Should().Be(new string('a', 40));
        download.Hashes.Sha512.Should().Be(new string('b', 128));
        var overrideFile = inspection.Overrides.Should().ContainSingle().Subject;
        overrideFile.Path.Should().Be("config/value.txt");
        overrideFile.ArchiveEntry.Should().Be("overrides/config/value.txt");
        overrideFile.Hashes.Sha512.Should().HaveLength(128);
    }

    [Theory]
    [InlineData(12, "resourcepacks")]
    [InlineData(6552, "shaderpacks")]
    [InlineData(6, "mods")]
    [InlineData(9999, "mods")]
    public async Task Inspect_ChoosesTheInstallDirectoryFromTheClassId(
        int classId, string directory)
    {
        var pack = CreatePack(Manifest);
        var resolver = new Resolver((238222, 111, File("content.zip", classId)));

        var inspection = await CurseForgePackInspector.InspectAsync(pack, resolver);

        inspection!.Files.Should().ContainSingle()
            .Which.Path.Should().Be(directory + "/content.zip");
    }

    [Fact]
    public async Task Inspect_RefusesAFileTheAuthorWithheld()
    {
        var pack = CreatePack(Manifest);
        var resolver = new Resolver((238222, 111, null));

        var act = () => CurseForgePackInspector.InspectAsync(pack, resolver);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*opted out*");
    }

    [Fact]
    public async Task Inspect_RefusesAFileWithoutASupportedDigest()
    {
        var pack = CreatePack(Manifest);
        var resolver = new Resolver((238222, 111, File("a.jar", 6) with
        {
            Hashes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["md5"] = new string('m', 32),
            },
        }));

        var act = () => CurseForgePackInspector.InspectAsync(pack, resolver);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*supported digest*");
    }

    [Fact]
    public async Task Inspect_RefusesAnUnsafePublishedFileName()
    {
        var pack = CreatePack(Manifest);
        var resolver = new Resolver((238222, 111, File("../evil.jar", 6)));

        var act = () => CurseForgePackInspector.InspectAsync(pack, resolver);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*unsafe file name*");
    }

    [Fact]
    public async Task Inspect_RefusesAnUnknownLoader()
    {
        var manifest = Manifest.Replace(
            "forge-47.2.0", "unknown-1.0", StringComparison.Ordinal);
        var pack = CreatePack(manifest);
        var resolver = new Resolver((238222, 111, File("mods/a.jar", 6)));

        var act = () => CurseForgePackInspector.InspectAsync(pack, resolver);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*Unknown loader*");
    }

    [Fact]
    public async Task Inspect_RefusesAnOverrideThatCollidesWithADownload()
    {
        var pack = CreatePack(
            Manifest,
            ("overrides/mods/jei.jar", "override"));
        var resolver = new Resolver((238222, 111, File("jei.jar", 6)));

        var act = () => CurseForgePackInspector.InspectAsync(pack, resolver);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*collides*");
    }

    [Fact]
    public async Task Inspect_ReturnsNullWithoutAManifest()
    {
        var pack = CreatePack(null, ("overrides/a.txt", "x"));
        var resolver = new Resolver();

        var inspection = await CurseForgePackInspector.InspectAsync(pack, resolver);

        inspection.Should().BeNull();
    }

    private static CurseForgeResolvedFile File(string fileName, int? classId) => new()
    {
        FileName = fileName,
        DownloadUrl = "https://cdn.example/" + fileName.Replace(' ', '_'),
        Hashes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sha1"] = new string('a', 40),
            ["sha512"] = new string('b', 128),
        },
        ExactSize = 10,
        ClassId = classId,
    };

    private static string CreatePack(string? manifest, params (string Path, string Content)[] entries)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cf-pack-{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        if (manifest is not null)
        {
            var entry = archive.CreateEntry("manifest.json");
            using var writer = new StreamWriter(entry.Open());
            writer.Write(manifest);
        }
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }
        return path;
    }

    private sealed class Resolver(
        params (int ProjectId, int FileId, CurseForgeResolvedFile? File)[] answers)
        : ICurseForgeFileResolver
    {
        public Task<CurseForgeResolvedFile?> ResolveAsync(
            int projectId, int fileId, CancellationToken ct = default)
            => Task.FromResult(answers
                .Where(answer => answer.ProjectId == projectId && answer.FileId == fileId)
                .Select(answer => answer.File)
                .FirstOrDefault());
    }
}
