using System.IO.Compression;
using FluentAssertions;
using ReLib.Mods.Import.Importers;

namespace ReLib.Mods.Import.Tests;

public sealed class TechnicImporterTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(), "relib-technic-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task TryImportAsync_ExtractsKnownContentAndSkipsOtherFiles()
    {
        var pack = CreateZip(
            ("mods/a.jar", "mod"),
            ("config/settings.cfg", "config"),
            ("resourcepacks/pack.zip", "resource"),
            ("README.txt", "ignore"));
        var instance = Path.Combine(_tempDir, "instance");
        var importer = new TechnicImporter(new HttpClient());

        var result = await importer.TryImportAsync(pack, instance);

        result.Should().NotBeNull();
        result!.Name.Should().Be(Path.GetFileNameWithoutExtension(pack));
        File.ReadAllText(Path.Combine(instance, "mods", "a.jar")).Should().Be("mod");
        File.ReadAllText(Path.Combine(instance, "config", "settings.cfg")).Should().Be("config");
        File.Exists(Path.Combine(instance, "README.txt")).Should().BeFalse();
    }

    [Fact]
    public async Task TryImportAsync_ZipSlipEntry_IsSkippedWithWarning()
    {
        var pack = CreateZip(
            ("mods/a.jar", "mod"),
            ("mods/../../../escaped.jar", "escape"));
        var instance = Path.Combine(_tempDir, "instance");
        var importer = new TechnicImporter(new HttpClient());

        var result = await importer.TryImportAsync(pack, instance);

        result.Should().NotBeNull();
        result!.Summary.Should().Contain("warnings");
        File.Exists(Path.Combine(_tempDir, "escaped.jar")).Should().BeFalse();
    }

    [Fact]
    public async Task TryImportAsync_PreCancelled_PropagatesCancellation()
    {
        var pack = CreateZip(("mods/a.jar", "mod"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var importer = new TechnicImporter(new HttpClient());

        var act = () => importer.TryImportAsync(
            pack, Path.Combine(_tempDir, "instance"), ct: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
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

    private string CreateZip(params (string Path, string Content)[] entries)
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, $"technic-{Guid.NewGuid():N}.zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return path;
    }
}
