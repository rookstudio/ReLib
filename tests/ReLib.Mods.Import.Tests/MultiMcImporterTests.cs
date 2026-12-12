using System.IO.Compression;
using System.Net;
using System.Text;
using FluentAssertions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Importers;

namespace ReLib.Mods.Import.Tests;

public class MultiMcImporterTests
{
    [Fact]
    public async Task Inspect_MapsComponentsToRootsAndStagesGameFilesAsOverrides()
    {
        var pack = CreateZip(
            ("instance.cfg", "name=My Pack\n"),
            ("mmc-pack.json",
                """
                { "formatVersion": 1, "components": [
                    { "uid": "net.minecraft", "version": "1.20.1" },
                    { "uid": "org.lwjgl3", "version": "3.3.1" },
                    { "uid": "net.fabricmc.fabric-loader", "version": "0.15.11" }
                ] }
                """),
            (".minecraft/mods/sodium.jar", "jar-bytes"),
            (".minecraft/config/sodium.properties", "mixin=on"));

        var inspection = await new MultiMcImporter(new HttpClient()).InspectAsync(pack);

        inspection.Should().NotBeNull();
        inspection!.Format.Should().Be(ImportPackFormat.MultiMc);
        inspection.Name.Should().Be("My Pack");
        inspection.VersionId.Should().Be("1");
        inspection.Roots.Select(root => (root.Uid, root.Version)).Should().Equal(
            ("net.minecraft", "1.20.1"),
            ("org.lwjgl3", "3.3.1"),
            ("net.fabricmc.fabric-loader", "0.15.11"));
        inspection.Files.Should().BeEmpty("a Prism instance declares no remote downloads");
        inspection.Overrides.Select(item => item.Path)
            .Should().BeEquivalentTo("mods/sodium.jar", "config/sodium.properties");
        var mod = inspection.Overrides.Single(item => item.Path == "mods/sodium.jar");
        mod.ArchiveEntry.Should().Be(".minecraft/mods/sodium.jar");
        mod.Size.Should().Be(Encoding.UTF8.GetByteCount("jar-bytes"));
        mod.Hashes.Sha512.Should().HaveLength(128);
        mod.Hashes.Sha256.Should().HaveLength(64);
    }

    [Fact]
    public async Task Inspect_AcceptsTheDotlessMinecraftDirectorySpelling()
    {
        var pack = CreateZip(
            ("mmc-pack.json",
                """
                { "formatVersion": 1, "components": [
                    { "uid": "net.minecraft", "version": "1.20.1" } ] }
                """),
            ("minecraft/options.txt", "fov:70"));

        var inspection = await new MultiMcImporter(new HttpClient()).InspectAsync(pack);

        inspection.Should().NotBeNull();
        inspection!.Overrides.Should().ContainSingle()
            .Which.ArchiveEntry.Should().Be("minecraft/options.txt");
    }

    [Fact]
    public async Task Inspect_ReturnsNullForAnArchiveWithoutAComponentIndex()
    {
        var pack = CreateZip((".minecraft/options.txt", "x"));

        var inspection = await new MultiMcImporter(new HttpClient()).InspectAsync(pack);

        inspection.Should().BeNull();
    }

    [Fact]
    public async Task Inspect_RejectsAnInstanceWithoutAMinecraftComponent()
    {
        var pack = CreateZip(
            ("mmc-pack.json",
                """
                { "formatVersion": 1, "components": [
                    { "uid": "net.fabricmc.fabric-loader", "version": "0.15.11" } ] }
                """));

        var act = () => new MultiMcImporter(new HttpClient()).InspectAsync(pack);

        await act.Should().ThrowAsync<ModpackImportException>()
            .WithMessage("*Minecraft version*");
    }

    [Fact]
    public async Task Inspector_DetectsAndInspectsByMarkerFile()
    {
        var pack = CreateZip(
            ("mmc-pack.json",
                """
                { "formatVersion": 1, "components": [
                    { "uid": "net.minecraft", "version": "1.20.1" } ] }
                """),
            ("minecraft/options.txt", "fov:70"));

        var inspection = await ModpackInspector.InspectAsync(pack);

        inspection.Should().NotBeNull();
        inspection!.Format.Should().Be(ImportPackFormat.MultiMc);
    }

    [Fact]
    public async Task TryImportAsync_ExtractsContentFromMinecraftFolder()
    {
        // MultiMC/Prism packs keep metadata at the zip root and live game content
        // under `minecraft/`. Regression: root-only extraction matched nothing,
        // so the instance's game dir was never populated.
        var pack = CreateZip(
            ("instance.cfg", "MinecraftVersion=1.20.1\nname=HoxLand"),
            ("mmc-pack.json", "{}"),
            ("minecraft/mods/a.jar", "a"),
            ("minecraft/config/settings.toml", "s"),
            ("minecraft/options.txt", "options"),
            ("minecraft/servers.dat", "servers"),
            ("minecraft/saves/world/level.dat", "level"),
            ("minecraft/resourcepacks/custom.zip", "pack"),
            ("minecraft/logs/latest.log", "junk"),
            ("mods/root.jar", "root"));

        var instance = NewTempDir();
        var importer = new MultiMcImporter(new HttpClient());

        var result = await importer.TryImportAsync(pack, instance);

        result.Should().NotBeNull();
        result!.McVersion.Should().Be("1.20.1");
        result.Name.Should().Be("HoxLand");
        result.Mods.Should().ContainSingle(m => m.FileName == "a.jar");
        File.ReadAllText(Path.Combine(instance, "mods", "a.jar")).Should().Be("a");
        File.ReadAllText(Path.Combine(instance, "config", "settings.toml")).Should().Be("s");
        // whole content root incl. settings is captured; transient junk is not
        File.ReadAllText(Path.Combine(instance, "options.txt")).Should().Be("options");
        File.ReadAllText(Path.Combine(instance, "servers.dat")).Should().Be("servers");
        File.ReadAllText(Path.Combine(instance, "saves", "world", "level.dat")).Should().Be("level");
        File.ReadAllText(Path.Combine(instance, "resourcepacks", "custom.zip")).Should().Be("pack");
        File.Exists(Path.Combine(instance, "logs", "latest.log")).Should().BeFalse();
        File.Exists(Path.Combine(instance, "mods", "root.jar")).Should().BeFalse();
    }

    [Fact]
    public async Task TryImportAsync_FallsBackToMmcPackJson_WhenInstanceCfgLacksVersion()
    {
        // Prism-managed (e.g. modrinth) packs omit MinecraftVersion/IntendedVersion
        // from instance.cfg — the version and loader live only in mmc-pack.json
        // components. Regression: the importer returned null, so nothing was imported.
        var pack = CreateZip(
            ("instance.cfg", "name=HoxLand S1\nManagedPackType=modrinth\n"),
            ("mmc-pack.json",
                """
                { "components": [
                    { "uid": "net.minecraft", "version": "1.20.1" },
                    { "uid": "net.fabricmc.fabric-loader", "version": "0.15.0" }
                ] }
                """),
            ("minecraft/mods/a.jar", "a"),
            ("minecraft/config/settings.toml", "s"));
        var instance = NewTempDir();
        var importer = new MultiMcImporter(new HttpClient());

        var result = await importer.TryImportAsync(pack, instance);

        result.Should().NotBeNull();
        result!.McVersion.Should().Be("1.20.1");
        result.Loader.Should().Be("fabric");
        result.LoaderVersion.Should().Be("0.15.0");
        result.Name.Should().Be("HoxLand S1");
        result.Mods.Should().ContainSingle(m => m.FileName == "a.jar");
        File.ReadAllText(Path.Combine(instance, "mods", "a.jar")).Should().Be("a");
    }

    [Fact]
    public async Task TryImportAsync_DetectsFabricFromCanonicalPatchUid()
    {
        var pack = CreateZip(
            ("instance.cfg", "MinecraftVersion=1.20.1\nname=Pack\n"),
            ("patches/net.fabricmc.fabric-loader.json",
                """{ "uid": "net.fabricmc.fabric-loader", "version": "0.15.0", "name": "Fabric Loader" }"""),
            ("minecraft/mods/a.jar", "a"));
        var instance = NewTempDir();
        var importer = new MultiMcImporter(new HttpClient());

        var result = await importer.TryImportAsync(pack, instance);

        result.Should().NotBeNull();
        result!.Loader.Should().Be("fabric");
        result.LoaderVersion.Should().Be("0.15.0");
    }

    // ── Helpers ────────────────────────────────────────────────

    private static string CreateZip(params (string Path, string Content)[] entries)
    {
        var path = Path.Combine(Path.GetTempPath(), $"pack-{Guid.NewGuid():N}.zip");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
        }
        return path;
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"relib-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
