using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;

namespace ReLib.Mods.Tests;

public class ConcurrentAccessTests : IDisposable
{
    private readonly HttpClient _http = new(new FakeHttpMessageHandler());
    private readonly ModManager _manager;
    private readonly string _modsDir;
    private readonly string _sourceDir;
    private readonly string _baseDir;

    public ConcurrentAccessTests()
    {
        _manager = new ModManager(_http, ownsClient: false);
        _baseDir = Path.Combine(Path.GetTempPath(), "ReLibMods_Conc_" + Guid.NewGuid().ToString("N"));
        _modsDir = Path.Combine(_baseDir, "mods");
        _sourceDir = Path.Combine(_baseDir, "source");
        Directory.CreateDirectory(_modsDir);
        Directory.CreateDirectory(_sourceDir);
    }

    private string SourcePath(string name) => Path.Combine(_sourceDir, name);

    [Fact]
    public async Task MultipleMods_ShouldInstallConcurrently_Safely()
    {
        var tasks = new List<Task<Mod>>();
        for (int i = 0; i < 5; i++)
        {
            var jarPath = SourcePath($"concurrent_{i}.jar");
            await File.WriteAllBytesAsync(jarPath, [0x50, 0x4B, 0x03, 0x04, (byte)i]);
            tasks.Add(_manager.InstallModFromFileAsync(jarPath, _modsDir));
        }

        var mods = await Task.WhenAll(tasks);

        mods.Should().HaveCount(5);
        mods.Select(m => m.FileName).Should().BeEquivalentTo(
            Enumerable.Range(0, 5).Select(i => $"concurrent_{i}.jar"));

        var listed = await _manager.ListModsAsync(_modsDir);
        listed.Should().HaveCount(5);
    }

    [Fact]
    public async Task ConcurrentRemove_ShouldBeSafe()
    {
        for (int i = 0; i < 3; i++)
        {
            var jarPath = SourcePath($"cremove_{i}.jar");
            await File.WriteAllBytesAsync(jarPath, [0x50, 0x4B, 0x03, 0x04]);
            await _manager.InstallModFromFileAsync(jarPath, _modsDir);
        }

        var listed = await _manager.ListModsAsync(_modsDir);
        listed.Should().HaveCount(3);

        var removeTasks = listed.Select(m => _manager.RemoveModAsync(m.Id, _modsDir));
        var results = await Task.WhenAll(removeTasks);

        results.Should().AllBeEquivalentTo(true);

        var remaining = await _manager.ListModsAsync(_modsDir);
        remaining.Should().BeEmpty();
    }

    [Fact]
    public async Task InstallAndList_Concurrently_ShouldNotCorrupt()
    {
        var tasks = new List<Task>();
        for (int i = 0; i < 5; i++)
        {
            var jarPath = SourcePath($"race_{i}.jar");
            await File.WriteAllBytesAsync(jarPath, [0x50, 0x4B, 0x03, 0x04]);

            tasks.Add(_manager.InstallModFromFileAsync(jarPath, _modsDir));
            tasks.Add(Task.Run(async () =>
            {
                await _manager.ListModsAsync(_modsDir);
            }));
        }

        await Task.WhenAll(tasks);

        var finalList = await _manager.ListModsAsync(_modsDir);
        finalList.Should().HaveCount(5);
    }

    public void Dispose()
    {
        _http.Dispose();
        _manager.Dispose();
        if (Directory.Exists(_baseDir))
            Directory.Delete(_baseDir, recursive: true);
    }
}
