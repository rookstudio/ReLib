using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Import.Importers;

namespace ReLib.Mods.Import.Tests;

public sealed class MrPackInspectionTests
{
    [Fact]
    public async Task Inspect_ReturnsCompletePlan_WithoutWritesOrRequests()
    {
        var content = Encoding.UTF8.GetBytes("mod-content");
        var sha1 = Convert.ToHexStringLower(SHA1.HashData(content));
        var manifest = """
            {"formatVersion":1,"game":"minecraft","versionId":"pack-1","name":"Plan Pack",
             "summary":"summary","files":[{"path":"mods/example.jar","hashes":{"sha1":"SHA1"},
             "downloads":["https://cdn.example/example.jar"],"fileSize":SIZE,
             "env":{"client":"required","server":"unsupported"}}],
             "dependencies":{"minecraft":"1.21.1","fabric-loader":"0.16.0"}}
            """
            .Replace("SHA1", sha1, StringComparison.Ordinal)
            .Replace("SIZE", content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
                StringComparison.Ordinal);
        var pack = CreateMrPack(manifest, ("overrides/config/settings.toml", "setting=true"));
        var handler = new CountingHandler();
        var importer = new MrPackImporter(new HttpClient(handler));
        var before = Directory.GetFileSystemEntries(Path.GetDirectoryName(pack)!).ToHashSet();

        var result = await importer.InspectAsync(pack);

        result.Should().NotBeNull();
        result!.Name.Should().Be("Plan Pack");
        result.VersionId.Should().Be("pack-1");
        result.Roots.Select(root => (root.Uid, root.Version)).Should().Equal(
            ("net.minecraft", "1.21.1"), ("net.fabricmc.fabric-loader", "0.16.0"));
        result.Files.Should().ContainSingle();
        result.Files[0].Downloads.Should().Equal("https://cdn.example/example.jar");
        result.Files[0].Size.Should().Be(content.Length);
        result.Files[0].Environment.Server.ToString().Should().Be("Unsupported");
        result.Overrides.Should().ContainSingle(entry =>
            entry.Path == "config/settings.toml" && entry.Size == 12);
        result.Overrides[0].ArchiveEntry.Should().Be("overrides/config/settings.toml");
        result.Overrides[0].Hashes.Sha512.Should().HaveLength(128);
        result.Overrides[0].Hashes.Sha256.Should().HaveLength(64);
        handler.Calls.Should().Be(0);
        Directory.GetFileSystemEntries(Path.GetDirectoryName(pack)!).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Inspect_PreservesCaseInsensitiveLegacyManifestParsing()
    {
        var manifest = ValidManifest("mods/a.jar")
            .Replace("\"game\"", "\"Game\"", StringComparison.Ordinal)
            .Replace("\"files\"", "\"Files\"", StringComparison.Ordinal)
            .Replace("\"versionId\"", "\"VersionId\"", StringComparison.Ordinal);
        var pack = CreateMrPack(manifest);

        var result = await Importer().InspectAsync(pack);

        result.Should().NotBeNull();
        result!.Files.Should().ContainSingle();
    }

    [Fact]
    public async Task Inspect_RejectsMissingRequiredManifestMembers()
    {
        var pack = CreateMrPack("""
            {"formatVersion":1,"game":"minecraft","versionId":"1","name":"Test"}
            """);

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*Minecraft dependency is required*");
    }

    [Fact]
    public async Task Inspect_RejectsTraversalBeforeWriting()
    {
        var manifest = ValidManifest("../outside.jar");
        var pack = CreateMrPack(manifest);
        var importer = new MrPackImporter(new HttpClient(new CountingHandler()));

        var act = () => importer.InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*Unsafe manifest file path*");
    }

    [Fact]
    public async Task Inspect_RejectsCaseCollidingTargets()
    {
        var first = FileJson("mods/A.jar");
        var second = FileJson("mods/a.jar");
        var pack = CreateMrPack(Manifest($"{first},{second}"));
        var importer = new MrPackImporter(new HttpClient(new CountingHandler()));

        var act = () => importer.InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*case-colliding target*");
    }

    [Fact]
    public async Task Inspect_RejectsManifestOverrideCollision()
    {
        var pack = CreateMrPack(
            ValidManifest("config/settings.toml"),
            ("overrides/config/settings.toml", "embedded"));
        var importer = new MrPackImporter(new HttpClient(new CountingHandler()));

        var act = () => importer.InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*Duplicate or case-colliding target*");
    }

    [Fact]
    public async Task Inspect_RejectsSymbolicLinkOverride()
    {
        var pack = CreateMrPack(ValidManifest("mods/a.jar"));
        using (var archive = ZipFile.Open(pack, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry("overrides/config/link");
            entry.ExternalAttributes = 0xA000 << 16;
            using var writer = new StreamWriter(entry.Open());
            writer.Write("target");
        }
        var importer = new MrPackImporter(new HttpClient(new CountingHandler()));

        var act = () => importer.InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*symbolic link*");
    }

    [Fact]
    public async Task Inspect_RejectsHighCompressionRatioOverride()
    {
        var compressed = new string('x', 1_100_000);
        var pack = CreateMrPack(
            ValidManifest("mods/a.jar"), ("overrides/config/bomb.txt", compressed));
        var importer = new MrPackImporter(new HttpClient(new CountingHandler()));

        var act = () => importer.InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*compression ratio limit*");
    }

    [Fact]
    public async Task Inspect_RejectsMissingMirrors()
    {
        var file = FileJson("mods/a.jar").Replace(
            "[\"https://cdn.example/a\"]", "[]", StringComparison.Ordinal);
        var pack = CreateMrPack(Manifest(file));
        var importer = new MrPackImporter(new HttpClient(new CountingHandler()));

        var act = () => importer.InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*no download mirrors*");
    }

    private static async Task AssertUnsafeArchiveEntryAsync(
        string path, string expectedMessage)
    {
        var pack = CreateMrPack(ValidManifest("mods/a.jar"), (path, "content"));
        var importer = Importer();

        var act = () => importer.InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage(expectedMessage);
    }

    public static TheoryData<string, string> UnsafeArchiveEntries => new()
    {
        { "../outside.txt", "*unsafe path*" },
        { "/absolute.txt", "*absolute path*" },
        { "C:/absolute.txt", "*absolute path*" },
        { "overrides\\config\\bad.txt", "*backslash*" },
    };

    [Fact]
    public async Task Inspect_MissingManifest_ReturnsNull()
    {
        var root = NewTempDir();
        var pack = Path.Combine(root, "unknown.mrpack");
        using (var archive = ZipFile.Open(pack, ZipArchiveMode.Create))
            WriteEntry(archive, "content.txt", "content");

        var result = await Importer().InspectAsync(pack);

        result.Should().BeNull();
    }

    [Fact]
    public async Task Inspect_RejectsZip64EntrySentinelBeforeMaterializingEntries()
    {
        var pack = CreateMrPack(ValidManifest("mods/a.jar"));
        var bytes = await File.ReadAllBytesAsync(pack);
        var endOffset = FindEndRecord(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(endOffset + 8, 2), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(endOffset + 10, 2), ushort.MaxValue);
        await File.WriteAllBytesAsync(pack, bytes);

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*ZIP64 archives are not supported*");
    }

    [Theory]
    [MemberData(nameof(UnsafeArchiveEntries))]
    public async Task Inspect_RejectsUnsafeArchiveEntriesTheory(
        string path, string expectedMessage)
    {
        await AssertUnsafeArchiveEntryAsync(path, expectedMessage);
    }

    [Fact]
    public async Task Inspect_RejectsNulInManifestPath()
    {
        var manifest = ValidManifest("mods\\u0000bad.jar");
        var pack = CreateMrPack(manifest);

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*contains NUL*");
    }

    [Fact]
    public async Task Inspect_RejectsDuplicateManifestEntries()
    {
        var root = NewTempDir();
        var pack = Path.Combine(root, "duplicate.mrpack");
        using (var archive = ZipFile.Open(pack, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "modrinth.index.json", ValidManifest("mods/a.jar"));
            WriteEntry(archive, "modrinth.index.json", ValidManifest("mods/b.jar"));
        }

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*Duplicate or case-colliding archive entries*");
    }

    [Fact]
    public async Task Inspect_RejectsDuplicateArchiveEntriesIgnoringCase()
    {
        var pack = CreateMrPack(
            ValidManifest("mods/a.jar"),
            ("overrides/config/A.txt", "first"),
            ("overrides/config/a.txt", "second"));

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*case-colliding archive entries*");
    }

    [Fact]
    public async Task Inspect_RejectsFileChildCollision()
    {
        var pack = CreateMrPack(
            ValidManifest("mods/a.jar"),
            ("overrides/config", "file"),
            ("overrides/config/settings.txt", "child"));

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*file and child entry collide*");
    }

    [Fact]
    public async Task Inspect_RejectsCaseCollidingHierarchy()
    {
        var pack = CreateMrPack(
            ValidManifest("mods/a.jar"),
            ("overrides/Config/", ""),
            ("overrides/config/settings.txt", "child"));

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*Case-colliding archive hierarchy*");
    }

    [Fact]
    public async Task Inspect_RejectsSpecialUnixEntry()
    {
        var pack = CreateMrPack(ValidManifest("mods/a.jar"));
        using (var archive = ZipFile.Open(pack, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry("overrides/config/device");
            entry.ExternalAttributes = 0x2000 << 16;
        }

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*special file*");
    }

    [Fact]
    public async Task Inspect_RejectsImplicitDirectoryCaseCollisions()
    {
        var pack = CreateMrPack(
            ValidManifest("mods/a.jar"),
            ("overrides/Config/a.txt", "first"),
            ("overrides/config/b.txt", "second"));

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*Case-colliding archive hierarchy*");
    }

    [Fact]
    public async Task Inspect_RejectsDosReparsePointEntry()
    {
        var pack = CreateMrPack(ValidManifest("mods/a.jar"));
        using (var archive = ZipFile.Open(pack, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry("overrides/config/reparse");
            entry.ExternalAttributes = 0x0400;
        }

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*special file*");
    }

    [Fact]
    public async Task Inspect_RejectsManifestFileChildCollision()
    {
        var pack = CreateMrPack(Manifest(
            $"{FileJson("config")},{FileJson("config/settings.toml")}"));

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*File target and child target collide*");
    }

    [Fact]
    public async Task Inspect_RejectsManifestOverrideHierarchyCollision()
    {
        var pack = CreateMrPack(
            ValidManifest("config"),
            ("overrides/config/settings.toml", "embedded"));

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*File target and child target collide*");
    }

    [Fact]
    public async Task Inspect_ClassifiesOnlyExactOverridesRoot_AndSortsOutputs()
    {
        var pack = CreateMrPack(
            Manifest($"{FileJson("z/z.jar")},{FileJson("a/a.jar")}"),
            ("root/ignored.txt", "ignored"),
            ("overrides/z.txt", "z"),
            ("overrides/a.txt", "a"));

        var result = await Importer().InspectAsync(pack);

        result!.Files.Select(file => file.Path).Should().Equal("a/a.jar", "z/z.jar");
        result.Overrides.Select(file => file.Path).Should().Equal("a.txt", "z.txt");
    }

    [Fact]
    public async Task Inspect_AcceptsASha256OnlyFile()
    {
        var file = """
            {"path":"mods/a.jar","hashes":{"sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},
             "downloads":["https://cdn.example/a"],"fileSize":1}
            """;
        var pack = CreateMrPack(Manifest(file));

        var result = await Importer().InspectAsync(pack);

        result.Should().NotBeNull();
        result!.Files.Should().ContainSingle();
        result.Files[0].Hashes.Sha256.Should().Be(new string('a', 64));
        result.Files[0].Hashes.Sha1.Should().BeNull();
        result.Files[0].Hashes.Sha512.Should().BeNull();
    }

    [Fact]
    public async Task Inspect_RejectsANonHttpsDownload()
    {
        var file = """
            {"path":"mods/a.jar","hashes":{"sha1":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},
             "downloads":["http://cdn.example/a"],"fileSize":1}
            """;
        var pack = CreateMrPack(Manifest(file));

        var act = () => Importer().InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*HTTPS*");
    }

    [Fact]
    public async Task Inspect_SkipsFilesMarkedClientUnsupported()
    {
        var file = """
            {"path":"mods/server-only.jar","hashes":{"sha1":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},
             "downloads":["https://cdn.example/a"],"fileSize":1,
             "env":{"client":"unsupported","server":"required"}}
            """;
        var pack = CreateMrPack(Manifest(file));

        var result = await Importer().InspectAsync(pack);

        result.Should().NotBeNull();
        result!.Files.Should().BeEmpty();
    }

    [Fact]
    public async Task LegacyImport_InstanceDirectoryWithTrailingSeparator_StillConfines()
    {
        var pack = CreateMrPack(ValidManifest("config/settings.toml"));
        var instance = NewTempDir() + Path.DirectorySeparatorChar;

        await Importer(HttpStatusCode.InternalServerError).TryImportAsync(pack, instance);

        File.Exists(Path.Combine(instance, "config", "settings.toml")).Should().BeTrue();
    }

    [Fact]
    public async Task LegacyImport_HashMismatchIsDiscarded()
    {
        var pack = CreateMrPack(ValidManifest("mods/a.jar"));
        var instance = NewTempDir();
        var importer = new MrPackImporter(new HttpClient(new CountingHandler()));

        var result = await importer.TryImportAsync(pack, instance);

        result.Should().NotBeNull();
        result!.Mods.Should().BeEmpty();
        File.Exists(Path.Combine(instance, "mods", "a.jar")).Should().BeFalse();
    }

    [Fact]
    public async Task LegacyImport_FailedModDownloadIsSkipped()
    {
        var pack = CreateMrPack(ValidManifest("mods/a.jar"));
        var instance = NewTempDir();
        var importer = new MrPackImporter(new HttpClient(
            new CountingHandler(HttpStatusCode.InternalServerError)));

        var result = await importer.TryImportAsync(pack, instance);

        result!.Mods.Should().BeEmpty();
        File.Exists(Path.Combine(instance, "mods", "a.jar")).Should().BeFalse();
    }

    [Fact]
    public async Task LegacyImport_FailedNonModDownloadCreatesPlaceholder()
    {
        var pack = CreateMrPack(ValidManifest("config/settings.toml"));
        var instance = NewTempDir();
        var importer = new MrPackImporter(new HttpClient(
            new CountingHandler(HttpStatusCode.InternalServerError)));

        var result = await importer.TryImportAsync(pack, instance);

        result.Should().NotBeNull();
        new FileInfo(Path.Combine(instance, "config", "settings.toml")).Length.Should().Be(0);
    }

    [Fact]
    public async Task LegacyImport_AppliesOnlyValidatedExactOverrides()
    {
        var pack = CreateMrPack(
            ValidManifest("mods/a.jar"),
            ("root/ignored.txt", "ignored"),
            ("overrides/config/applied.txt", "applied"));
        var instance = NewTempDir();

        await Importer(HttpStatusCode.InternalServerError).TryImportAsync(pack, instance);

        File.ReadAllText(Path.Combine(instance, "config", "applied.txt")).Should().Be("applied");
        File.Exists(Path.Combine(instance, "ignored.txt")).Should().BeFalse();
    }

    [Fact]
    public async Task Inspect_PreCancelled_PropagatesCancellation()
    {
        var pack = CreateMrPack(ValidManifest("mods/a.jar"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => Importer().InspectAsync(pack, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static MrPackImporter Importer(HttpStatusCode status = HttpStatusCode.OK)
        => new(new HttpClient(new CountingHandler(status)));

    private static string ValidManifest(string path) => Manifest(FileJson(path));

    private static string Manifest(string files) => """
        {"formatVersion":1,"game":"minecraft","versionId":"1","name":"Test",
         "files":[FILES],"dependencies":{"minecraft":"1.21.1"}}
        """.Replace("FILES", files, StringComparison.Ordinal);

    private static string FileJson(string path) => """
        {"path":"PATH","hashes":{"sha1":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"},
         "downloads":["https://cdn.example/a"],"fileSize":1}
        """.Replace("PATH", path, StringComparison.Ordinal);

    private static string CreateMrPack(
        string manifest, params (string Path, string Content)[] entries)
    {
        var root = NewTempDir();
        var path = Path.Combine(root, "pack.mrpack");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        WriteEntry(archive, "modrinth.index.json", manifest);
        foreach (var (name, content) in entries)
            WriteEntry(archive, name, content);
        return path;
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }

    private static int FindEndRecord(byte[] bytes)
    {
        const uint signature = 0x06054B50;
        for (var offset = bytes.Length - 22; offset >= 0; offset--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4)) == signature)
                return offset;
        }
        throw new InvalidOperationException("Test ZIP has no end record.");
    }

    private static string NewTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mrpack-inspect-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class CountingHandler(HttpStatusCode status = HttpStatusCode.OK)
        : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
