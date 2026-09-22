using System.Formats.Tar;
using System.IO.Compression;
using FluentAssertions;
using ReLib.Engine.Java;

namespace ReLib.Engine.Tests;

public sealed class ArchiveExtractorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(), "relib-archive-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ExtractAsync_ZipWithRelativeTarget_ExtractsWithinTarget()
    {
        var archivePath = CreateZip(("jdk/bin/java", "runtime"));
        var originalDirectory = Environment.CurrentDirectory;
        Directory.CreateDirectory(_tempDir);
        var relativeTarget = Path.GetRelativePath(originalDirectory, Path.Combine(_tempDir, "runtime"));

        await ArchiveExtractor.ExtractAsync(archivePath, relativeTarget, CancellationToken.None);

        File.ReadAllText(Path.Combine(_tempDir, "runtime", "bin", "java"))
            .Should().Be("runtime");
    }

    [Theory]
    [InlineData("jdk/../../runtime-escape/payload", "runtime-escape")]
    [InlineData("jdk/../../../payload", null)]
    [InlineData("jdk/C:/payload", null)]
    public async Task ExtractAsync_ZipUnsafeEntry_RejectsAndDoesNotEscape(
        string entryName, string? siblingName)
    {
        var archivePath = CreateZip((entryName, "escaped"));
        var target = Path.Combine(_tempDir, "runtime");

        var act = () => ArchiveExtractor.ExtractAsync(archivePath, target, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidDataException>();
        if (siblingName != null)
            File.Exists(Path.Combine(_tempDir, siblingName, "payload")).Should().BeFalse();
    }

    [Fact]
    public async Task ExtractAsync_ZipCancellation_StopsBeforeWriting()
    {
        var archivePath = CreateZip(("jdk/bin/java", "runtime"));
        var target = Path.Combine(_tempDir, "runtime");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => ArchiveExtractor.ExtractAsync(archivePath, target, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        File.Exists(Path.Combine(target, "bin", "java")).Should().BeFalse();
    }

    [Fact]
    public async Task ExtractAsync_TarSiblingPrefixEscape_RejectsAndDoesNotEscape()
    {
        var archivePath = CreateTarGz(("jdk/../../runtime-escape/payload", "escaped"));
        var target = Path.Combine(_tempDir, "runtime");

        var act = () => ArchiveExtractor.ExtractAsync(archivePath, target, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidDataException>();
        File.Exists(Path.Combine(_tempDir, "runtime-escape", "payload")).Should().BeFalse();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best effort cleanup.
        }

        GC.SuppressFinalize(this);
    }

    private string CreateZip(params (string Name, string Content)[] entries)
    {
        Directory.CreateDirectory(_tempDir);
        var archivePath = Path.Combine(_tempDir, $"{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return archivePath;
    }

    private string CreateTarGz(params (string Name, string Content)[] entries)
    {
        Directory.CreateDirectory(_tempDir);
        var archivePath = Path.Combine(_tempDir, $"{Guid.NewGuid():N}.tar.gz");
        using var file = File.Create(archivePath);
        using var gzip = new GZipStream(file, CompressionLevel.Optimal);
        using var tar = new TarWriter(gzip);
        foreach (var (name, content) in entries)
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name)
            {
                DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content)),
            });
        }

        return archivePath;
    }
}
