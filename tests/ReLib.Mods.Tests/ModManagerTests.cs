using System.Text.Json;
using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;

namespace ReLib.Mods.Tests;

public class ModManagerTests : IDisposable
{
    private readonly HttpClient _http = new(new FakeHttpMessageHandler());
    private readonly ModManager _manager;
    private readonly string _modsDir;
    private readonly string _sourceDir;
    private readonly string _baseDir;

    public ModManagerTests()
    {
        _manager = new ModManager(_http, ownsClient: false);
        _baseDir = Path.Combine(Path.GetTempPath(), "ReLibModsTests_" + Guid.NewGuid().ToString("N"));
        _modsDir = Path.Combine(_baseDir, "mods");
        _sourceDir = Path.Combine(_baseDir, "source");
        Directory.CreateDirectory(_modsDir);
        Directory.CreateDirectory(_sourceDir);
    }

    private string SourcePath(string name) => Path.Combine(_sourceDir, name);

    [Fact]
    public async Task InstallModFromFileAsync_ShouldCopyAndTrackMod()
    {
        var sourceJar = SourcePath("test_mod.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);

        var mod = await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        mod.Id.Should().Be("manual:test_mod.jar");
        mod.FileName.Should().Be("test_mod.jar");
        mod.Source.Should().Be(ModSource.Manual);
        mod.Sha1.Should().NotBeNullOrEmpty();
        mod.Sha256.Should().NotBeNullOrEmpty();
        File.Exists(Path.Combine(_modsDir, "test_mod.jar")).Should().BeTrue();

        var manifest = await LoadManifestAsync();
        manifest.Should().ContainSingle(m => m.Id == mod.Id);
    }

    [Fact]
    public async Task InstallModFromFileAsync_Overwrite_ReplacesExistingFile()
    {
        var sourceJar = SourcePath("overwrite.jar");
        var targetJar = Path.Combine(_modsDir, "overwrite.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04, 0x01]);
        await File.WriteAllTextAsync(targetJar, "old-content");

        await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        (await File.ReadAllBytesAsync(targetJar)).Should().Equal(
            [0x50, 0x4B, 0x03, 0x04, 0x01]);
        Directory.GetFiles(_modsDir, ".*.tmp").Should().BeEmpty();
    }

    [Fact]
    public async Task InstallModFromFileAsync_PreCancelled_PreservesExistingFileAndCleansTemp()
    {
        var sourceJar = SourcePath("cancelled.jar");
        var targetJar = Path.Combine(_modsDir, "cancelled.jar");
        await File.WriteAllBytesAsync(sourceJar, new byte[1024]);
        await File.WriteAllTextAsync(targetJar, "existing-content");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => _manager.InstallModFromFileAsync(
            sourceJar, _modsDir, ct: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        (await File.ReadAllTextAsync(targetJar)).Should().Be("existing-content");
        Directory.GetFiles(_modsDir, ".*.tmp").Should().BeEmpty();
    }

    [Fact]
    public async Task ListModsAsync_ShouldReturnManifestedMods()
    {
        var sourceJar = SourcePath("listed_mod.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        var mods = await _manager.ListModsAsync(_modsDir);

        mods.Should().HaveCount(1);
        mods[0].FileName.Should().Be("listed_mod.jar");
    }

    [Fact]
    public async Task ListModsAsync_ShouldFallbackToScanningJars_WhenNoManifest()
    {
        await File.WriteAllBytesAsync(Path.Combine(_modsDir, "manual_fallback.jar"), [0x50, 0x4B, 0x03, 0x04]);

        var mods = await _manager.ListModsAsync(_modsDir);

        mods.Should().ContainSingle(m => m.FileName == "manual_fallback.jar");
        mods[0].Source.Should().Be(ModSource.Manual);
    }

    [Fact]
    public async Task RemoveModAsync_ShouldDeleteFileAndRemoveFromManifest()
    {
        var sourceJar = SourcePath("to_remove.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        var mod = await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        var result = await _manager.RemoveModAsync(mod.Id, _modsDir);

        result.Should().BeTrue();
        File.Exists(Path.Combine(_modsDir, "to_remove.jar")).Should().BeFalse();
        var manifest = await LoadManifestAsync();
        manifest.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveModAsync_ShouldReturnFalse_WhenNotFound()
    {
        var result = await _manager.RemoveModAsync("nonexistent:id", _modsDir);
        result.Should().BeFalse();
    }

    [Fact]
    public async Task RemoveModByFileAsync_ShouldDeleteByFilename()
    {
        var sourceJar = SourcePath("byfile.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        var result = await _manager.RemoveModByFileAsync("byfile.jar", _modsDir);

        result.Should().BeTrue();
        File.Exists(Path.Combine(_modsDir, "byfile.jar")).Should().BeFalse();
    }

    [Fact]
    public async Task GetModAsync_ShouldReturnModById()
    {
        var sourceJar = SourcePath("getme.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        var installed = await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        var found = await _manager.GetModAsync(installed.Id, _modsDir);

        found.Should().NotBeNull();
        found!.Id.Should().Be(installed.Id);
        found.FileName.Should().Be("getme.jar");
    }

    [Fact]
    public async Task GetModAsync_ShouldReturnNull_WhenNotFound()
    {
        var found = await _manager.GetModAsync("no-such-mod", _modsDir);
        found.Should().BeNull();
    }

    [Fact]
    public async Task CheckForUpdateAsync_ShouldReturnNull_ForManualMod()
    {
        var mod = new Mod { Id = "manual:test.jar", Name = "test", FileName = "test.jar", Source = ModSource.Manual };
        var result = await _manager.CheckForUpdateAsync(mod, new FakeProvider());
        result.Should().BeNull();
    }

    [Fact]
    public async Task CheckForUpdateAsync_ShouldReturnNull_WhenProviderMismatch()
    {
        var mod = new Mod { Id = "modrinth:abc", Name = "test", FileName = "test.jar", Source = ModSource.Modrinth };
        var result = await _manager.CheckForUpdateAsync(mod, new FakeProvider());
        result.Should().BeNull();
    }

    // ── McVersion / Loader stamping (A2) ──────────────────────

    [Fact]
    public async Task InstallModAsync_ShouldStampMcVersionAndLoader()
    {
        var provider = new FakeProvider
        {
            LatestVersion = new Mod
            {
                Id = "modrinth:sodium",
                Name = "Sodium",
                FileName = "sodium-1.21.1-fabric.jar",
                Source = ModSource.Modrinth,
                DownloadUrl = "https://files.example/sodium.jar",
            },
        };

        var mod = await _manager.InstallModAsync(
            provider, "sodium", fileId: null, "1.21.1", "fabric", _modsDir);

        mod.McVersion.Should().Be("1.21.1");
        mod.Loader.Should().Be("fabric");
    }

    [Fact]
    public async Task InstallModAsync_ShouldStampNulls_WhenFiltersEmpty()
    {
        var provider = new FakeProvider
        {
            LatestVersion = new Mod
            {
                Id = "modrinth:sodium",
                Name = "Sodium",
                FileName = "sodium.jar",
                Source = ModSource.Modrinth,
                DownloadUrl = "https://files.example/sodium.jar",
            },
        };

        var mod = await _manager.InstallModAsync(
            provider, "sodium", fileId: null, "", "  ", _modsDir);

        mod.McVersion.Should().BeNull();
        mod.Loader.Should().BeNull();
    }

    // ── Case-insensitive id lookup (A6) ───────────────────────

    [Fact]
    public async Task RemoveModAsync_ShouldMatchIdCaseInsensitively()
    {
        var provider = new FakeProvider
        {
            LatestVersion = new Mod
            {
                Id = "Modrinth:sodium",
                Name = "Sodium",
                FileName = "sodium.jar",
                Source = ModSource.Modrinth,
                DownloadUrl = "https://files.example/sodium.jar",
            },
        };
        await _manager.InstallModAsync(provider, "sodium", null, "1.21.1", "fabric", _modsDir);

        var removed = await _manager.RemoveModAsync("modrinth:sodium", _modsDir);

        removed.Should().BeTrue();
        (await _manager.ListModsAsync(_modsDir)).Should().BeEmpty();
    }

    // ── Jar metadata + source (full metadata, not filename stubs) ─

    private static async Task<string> CreateJarAsync(string dir, string name, params (string path, string content)[] entries)
    {
        var path = Path.Combine(dir, name);
        using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (var (entryPath, content) in entries)
            {
                var entry = zip.CreateEntry(entryPath);
                await using var w = new StreamWriter(entry.Open());
                await w.WriteAsync(content);
            }
        }
        return path;
    }

    [Fact]
    public async Task InstallModFromFileAsync_ReadsFabricMetadata()
    {
        var jar = await CreateJarAsync(_baseDir, "sodium-real.jar",
            ("fabric.mod.json", """{ "schemaVersion": 1, "id": "sodium", "name": "Sodium", "version": "0.6.13" }"""));

        var mod = await _manager.InstallModFromFileAsync(jar, _modsDir);

        mod.Name.Should().Be("Sodium");
        mod.Version.Should().Be("0.6.13");
        mod.Id.Should().Be("manual:sodium-real.jar");
        mod.Source.Should().Be(ModSource.Manual);
    }

    [Fact]
    public async Task InstallModFromFileAsync_ReadsForgeTomlMetadata()
    {
        var jar = await CreateJarAsync(_baseDir, "forge-mod.jar",
            ("META-INF/mods.toml", """
                modLoader="javafml"
                loaderVersion="[66,)"

                [[mods]]
                modId="example"
                version="1.2.3"
                displayName="Example Mod"
            """));

        var mod = await _manager.InstallModFromFileAsync(jar, _modsDir);

        mod.Name.Should().Be("Example Mod");
        mod.Version.Should().Be("1.2.3");
    }

    [Fact]
    public async Task InstallModFromFileAsync_MrPackSource_SetsMrPackId()
    {
        var jar = await CreateJarAsync(_baseDir, "packed-mod.jar",
            ("fabric.mod.json", """{ "name": "Packed Mod", "version": "3.2.1" }"""));

        var mod = await _manager.InstallModFromFileAsync(jar, _modsDir, source: ModSource.MrPack);

        mod.Source.Should().Be(ModSource.MrPack);
        mod.Id.Should().Be("mrpack:packed-mod.jar");
        mod.Name.Should().Be("Packed Mod");
    }

    [Fact]
    public async Task InstallModFromFileAsync_NoMetadata_FallsBackToFileName()
    {
        var jar = await CreateJarAsync(_baseDir, "unknown-mod.jar", ("random.txt", "not metadata"));

        var mod = await _manager.InstallModFromFileAsync(jar, _modsDir);

        mod.Name.Should().Be("unknown-mod");
        mod.Version.Should().BeNull();
    }

    [Fact]
    public async Task ListModsAsync_EnrichesLegacyStubManifestFromJar()
    {
        var jar = await CreateJarAsync(_baseDir, "old-mod.jar",
            ("fabric.mod.json", """{ "name": "Old Mod Real Name", "version": "4.5.6" }"""));
        // Simulate a pre-metadata manifest: stub name, no version.
        var legacy = new List<Mod>
        {
            new() { Id = "manual:old-mod.jar", Name = "old-mod", FileName = "old-mod.jar", Source = ModSource.Manual },
        };
        await File.WriteAllTextAsync(Path.Combine(_modsDir, ".mods.json"), JsonSerializer.Serialize(legacy, JsonOptions));
        File.Copy(jar, Path.Combine(_modsDir, "old-mod.jar"));

        var mods = await _manager.ListModsAsync(_modsDir);

        var mod = mods.Single();
        mod.Name.Should().Be("Old Mod Real Name");
        mod.Version.Should().Be("4.5.6");
        // Enriched manifest is persisted back.
        var persisted = JsonSerializer.Deserialize<List<Mod>>(
            await File.ReadAllTextAsync(Path.Combine(_modsDir, ".mods.json")), JsonOptions);
        persisted!.Single().Name.Should().Be("Old Mod Real Name");
        persisted!.Single().Version.Should().Be("4.5.6");
    }

    // ── Name/file-name resolution (id → name → fileName) ─────

    [Fact]
    public async Task GetModAsync_ResolvesByName()
    {
        var sourceJar = SourcePath("language-reload-1.7.7.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        var installed = await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        var byName = await _manager.GetModAsync("language-reload-1.7.7", _modsDir);

        byName.Should().NotBeNull();
        byName!.Id.Should().Be(installed.Id);
    }

    [Fact]
    public async Task GetModAsync_ResolvesByFileName()
    {
        var sourceJar = SourcePath("foo-bar.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        var installed = await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        var byFile = await _manager.GetModAsync("foo-bar.jar", _modsDir);

        byFile.Should().NotBeNull();
        byFile!.Id.Should().Be(installed.Id);
    }

    [Fact]
    public async Task RemoveModAsync_ResolvesByName()
    {
        var sourceJar = SourcePath("removable-mod.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        var installed = await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        var removed = await _manager.RemoveModAsync("removable-mod", _modsDir);

        removed.Should().BeTrue();
        (await _manager.ListModsAsync(_modsDir)).Should().BeEmpty();
    }

    [Fact]
    public async Task SetModEnabledAsync_ResolvesByName()
    {
        var sourceJar = SourcePath("toggleable-mod.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        var toggled = await _manager.SetModEnabledAsync("toggleable-mod", enabled: false, _modsDir);

        toggled.Should().BeTrue();
        var after = await _manager.GetModAsync("toggleable-mod", _modsDir);
        after!.IsEnabled.Should().BeFalse();
    }

    // ── SetModEnabledAsync (A7) ───────────────────────────────

    [Fact]
    public async Task SetModEnabledAsync_ShouldDisableAndReenableWithFileRename()
    {
        var sourceJar = SourcePath("toggle.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        var mod = await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        // Disable: file renamed to .disabled, flag flipped
        var disabled = await _manager.SetModEnabledAsync(mod.Id, enabled: false, _modsDir);
        disabled.Should().BeTrue();
        File.Exists(Path.Combine(_modsDir, "toggle.jar")).Should().BeFalse();
        File.Exists(Path.Combine(_modsDir, "toggle.jar.disabled")).Should().BeTrue();
        var afterDisable = await _manager.GetModAsync(mod.Id, _modsDir);
        afterDisable!.IsEnabled.Should().BeFalse();
        afterDisable.FileName.Should().Be("toggle.jar.disabled");

        // Enable back: file renamed back, flag flipped
        var enabled = await _manager.SetModEnabledAsync(mod.Id, enabled: true, _modsDir);
        enabled.Should().BeTrue();
        File.Exists(Path.Combine(_modsDir, "toggle.jar")).Should().BeTrue();
        File.Exists(Path.Combine(_modsDir, "toggle.jar.disabled")).Should().BeFalse();
        var afterEnable = await _manager.GetModAsync(mod.Id, _modsDir);
        afterEnable!.IsEnabled.Should().BeTrue();
        afterEnable.FileName.Should().Be("toggle.jar");
    }

    [Fact]
    public async Task SetModEnabledAsync_ShouldReturnFalse_WhenModNotFound()
    {
        var result = await _manager.SetModEnabledAsync("missing:id", enabled: false, _modsDir);
        result.Should().BeFalse();
    }

    [Fact]
    public async Task SetModEnabledAsync_ShouldToggleFlag_WhenFileMissing()
    {
        var sourceJar = SourcePath("ghost.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        var mod = await _manager.InstallModFromFileAsync(sourceJar, _modsDir);
        File.Delete(Path.Combine(_modsDir, "ghost.jar"));

        var disabled = await _manager.SetModEnabledAsync(mod.Id, enabled: false, _modsDir);

        disabled.Should().BeTrue();
        var after = await _manager.GetModAsync(mod.Id, _modsDir);
        after!.IsEnabled.Should().BeFalse();
        after.FileName.Should().Be("ghost.jar"); // rename skipped, plain name kept
        File.Exists(Path.Combine(_modsDir, "ghost.jar.disabled")).Should().BeFalse();
    }

    // ── Configurable manifest path (A9) ───────────────────────

    [Fact]
    public async Task InstallModFromFileAsync_ShouldWriteManifestToCustomPath()
    {
        var customManifest = Path.Combine(_baseDir, "custom", "mods.json");
        var sourceJar = SourcePath("custom_path.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);

        await _manager.InstallModFromFileAsync(sourceJar, _modsDir, manifestPath: customManifest);

        File.Exists(customManifest).Should().BeTrue();
        File.Exists(Path.Combine(_modsDir, ".mods.json")).Should().BeFalse();

        var mods = await _manager.ListModsAsync(_modsDir, manifestPath: customManifest);
        mods.Should().ContainSingle(m => m.FileName == "custom_path.jar");
    }

    [Fact]
    public async Task WithoutManifestPath_DefaultManifestInsideModsDir()
    {
        var sourceJar = SourcePath("default_path.jar");
        await File.WriteAllBytesAsync(sourceJar, [0x50, 0x4B, 0x03, 0x04]);
        await _manager.InstallModFromFileAsync(sourceJar, _modsDir);

        File.Exists(Path.Combine(_modsDir, ".mods.json")).Should().BeTrue();

        var mods = await _manager.ListModsAsync(_modsDir);
        mods.Should().ContainSingle(m => m.FileName == "default_path.jar");
    }

    [Fact]
    public async Task ListModsAsync_ShouldMigrateLegacyManifestToCustomPath()
    {
        var customManifest = Path.Combine(_baseDir, "custom", "mods.json");
        var legacy = new List<Mod>
        {
            new()
            {
                Id = "Modrinth:sodium",
                Name = "Sodium",
                FileName = "sodium.jar",
                Source = ModSource.Modrinth,
            },
        };
        await File.WriteAllTextAsync(
            Path.Combine(_modsDir, ".mods.json"),
            JsonSerializer.Serialize(legacy, JsonOptions));

        var mods = await _manager.ListModsAsync(_modsDir, manifestPath: customManifest);

        mods.Should().ContainSingle(m => m.Id == "Modrinth:sodium");
        File.Exists(Path.Combine(_modsDir, ".mods.json")).Should().BeFalse();
        File.Exists(customManifest).Should().BeTrue();
    }

    public void Dispose()
    {
        _http.Dispose();
        _manager.Dispose();
        if (Directory.Exists(_baseDir))
            Directory.Delete(_baseDir, recursive: true);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private async Task<List<Mod>> LoadManifestAsync()
    {
        var path = Path.Combine(_modsDir, ".mods.json");
        if (!File.Exists(path)) return [];
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<Mod>>(stream, JsonOptions) ?? [];
    }
}
