using System.IO.Compression;
using ReLib.Mods.Metadata;

namespace ReLib.Mods.Tests.Metadata;

public static class JarMetadataReaderTests
{
    [Fact]
    public static async Task ReadFabricModJson_WithLiteralNewlineInDescription_ParsesOk()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("fabric.mod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    var json = "{\n" +
                               "  \"name\": \"Entity Texture Features\",\n" +
                               "  \"description\": \"Adds support.\nHas literal 0x0A here.\n- Random textures\",\n" +
                               "  \"version\": \"26.1-fabric\"\n" +
                               "}";
                    await writer.WriteAsync(json);
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Entity Texture Features", result.Name);
            Assert.Equal("26.1-fabric", result.Version);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    [Fact]
    public static async Task ReadFabricModJson_DescriptionWithoutControlChars_ParsesOk()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("fabric.mod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    await writer.WriteAsync("""
                    {"name": "Entity Texture Features", "description": "Adds support.", "version": "26.1-fabric"}
                    """);
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Entity Texture Features", result.Name);
            Assert.Equal("26.1-fabric", result.Version);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    [Fact]
    public static async Task ReadFabricModJson_WithTabInString_ParsesOk()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("fabric.mod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    var json = "{\"name\": \"Entity Texture Features\", \"description\": \"Has a\tliteral tab.\", \"version\": \"26.1-fabric\"}";
                    await writer.WriteAsync(json);
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    [Fact]
    public static async Task ReadNonExistentFile_ReturnsNull()
    {
        var result = await JarMetadataReader.ReadAsync("/nonexistent/path/mod.jar");
        Assert.Null(result);
    }

    [Fact]
    public static async Task ReadEmptyZip_ReturnsNull()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("somefile.txt");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    await writer.WriteAsync("Hello");
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.Null(result);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  Rift (1.13-1.14) — riftmod.json
    // ══════════════════════════════════════════════════════════════════

    [Fact]
    public static async Task ReadRiftModJson_ParsesOk()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("riftmod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    await writer.WriteAsync("""
                    {"id": "example", "name": "Example Rift Mod", "version": "1.0.0", "author": "Dev", "description": "A Rift mod"}
                    """);
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Example Rift Mod", result.Name);
            Assert.Equal("1.0.0", result.Version);
            Assert.Equal("A Rift mod", result.Description);
            Assert.Equal("Dev", result.Authors![0]);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  Meddle (1.9-1.12) — meddlemod.json
    // ══════════════════════════════════════════════════════════════════

    [Fact]
    public static async Task ReadMeddleModJson_ParsesOk()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("meddlemod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    await writer.WriteAsync("""
                    {"id": "meddle-mod", "name": "Meddle Mod", "version": "2.0", "author": "MeddleDev"}
                    """);
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Meddle Mod", result.Name);
            Assert.Equal("2.0", result.Version);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  Risugami's ModLoader (Beta → 1.6) — mod.info
    // ══════════════════════════════════════════════════════════════════

    [Fact]
    public static async Task ReadModInfo_ParsesOk()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("mod.info");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    await writer.WriteAsync("""
                    name=Old Timey Mod
                    version=1.0
                    author=Risugami
                    description=Hand-crafted pixels
                    """);
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Old Timey Mod", result.Name);
            Assert.Equal("1.0", result.Version);
            Assert.Equal("Hand-crafted pixels", result.Description);
            Assert.Equal("Risugami", result.Authors![0]);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    [Fact]
    public static async Task ReadModInfo_Minimal_ReturnsNull()
    {
        // mod.info with no name should not crash and return null
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("mod.info");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    await writer.WriteAsync("""
                    version=1.0
                    author=Someone
                    """);
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.Null(result);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  LiteLoader — litemod.json (synthetic complement to real integration)
    // ══════════════════════════════════════════════════════════════════

    [Fact]
    public static async Task ReadLiteLoaderModJson_ParsesOk()
    {
        var jarPath = Path.GetTempFileName() + ".litemod";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("litemod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    await writer.WriteAsync("""
                    {"name": "tinyweaks", "displayName": "Tiny Tweaks", "version": "1.0.0", "author": "masa"}
                    """);
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Tiny Tweaks", result.Name); // displayName preferred
            Assert.Equal("1.0.0", result.Version);
            Assert.Equal("masa", result.Authors![0]);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  Dispatch table — priority order
    // ══════════════════════════════════════════════════════════════════

    [Fact]
    public static async Task Read_WithMultipleFormats_PrefersHighestPriority()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                await AddEntryAsync(archive, "fabric.mod.json", """{"name": "Fabric Mod", "version": "1.0"}""");
                await AddEntryAsync(archive, "META-INF/mods.toml", "[[mods]]\ndisplayName = \"Forge Mod\"\nversion = \"1.0\"\n");
                await AddEntryAsync(archive, "mcmod.info", """[{"name": "Legacy Mod", "version": "1.0"}]""");
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Fabric Mod", result.Name);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    [Fact]
    public static async Task Read_WithModsTomlAndMcmodInfo_PrefersModsToml()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                await AddEntryAsync(archive, "META-INF/mods.toml", "[[mods]]\ndisplayName = \"Forge Mod\"\nversion = \"1.0\"\n");
                await AddEntryAsync(archive, "mcmod.info", """[{"name": "Legacy Mod", "version": "1.0"}]""");
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Forge Mod", result.Name);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    [Fact]
    public static async Task Read_WithMalformedFabricEntry_FallsThroughToModsToml()
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                await AddEntryAsync(archive, "fabric.mod.json", "{ not valid json !!!");
                await AddEntryAsync(archive, "META-INF/mods.toml", "[[mods]]\ndisplayName = \"Forge Mod\"\nversion = \"1.0\"\n");
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);
            Assert.NotNull(result);
            Assert.Equal("Forge Mod", result.Name);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    // ══════════════════════════════════════════════════════════════════
    //  Helpers
    // ══════════════════════════════════════════════════════════════════

    private static async Task AddEntryAsync(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        await using var writer = new StreamWriter(entry.Open());
        await writer.WriteAsync(content);
    }
}
