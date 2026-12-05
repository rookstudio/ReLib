using System.IO.Compression;
using ReLib.Mods.Metadata;

namespace ReLib.Mods.Tests.Metadata;

/// <summary>
/// Integration tests using synthetic JARs modelled after 10 real-world mods
/// across different loaders and Minecraft versions.
/// Every JAR is built programmatically — no external fixtures, no network.
/// </summary>
public static class JarMetadataReaderIntegrationTests
{
    [Fact]
    public static async Task Fabric_Sodium_1201_FullMetadata()
    {
        // Sodium 1.20.1 (Fabric) — authors as array of objects, version, description
        var json = """
        {
          "name": "Sodium",
          "version": "0.6.0",
          "description": "Modern rendering engine for Minecraft",
          "authors": [
            { "name": "CaffeineMC" },
            { "name": "embeddedt" }
          ]
        }
        """;

        var meta = await ReadFromFabricModJsonAsync(json);

        Assert.NotNull(meta);
        Assert.Equal("Sodium", meta!.Name);
        Assert.Equal("0.6.0", meta.Version);
        Assert.Equal("Modern rendering engine for Minecraft", meta.Description);
        Assert.Equal(2, meta.Authors?.Count);
        Assert.Equal("CaffeineMC", meta.Authors![0]);
        Assert.Equal("embeddedt", meta.Authors[1]);
    }

    [Fact]
    public static async Task Fabric_Lithium_1201_AuthorsAsStrings()
    {
        // Lithium 1.20.1 (Fabric) — authors as string array, no description
        var json = """
        {
          "name": "Lithium",
          "version": "0.12.1",
          "authors": ["CaffeineMC"]
        }
        """;

        var meta = await ReadFromFabricModJsonAsync(json);

        Assert.NotNull(meta);
        Assert.Equal("Lithium", meta!.Name);
        Assert.Equal("0.12.1", meta.Version);
        Assert.Null(meta.Description);
        Assert.Equal(1, meta.Authors?.Count);
        Assert.Equal("CaffeineMC", meta.Authors![0]);
    }

    [Fact]
    public static async Task Fabric_ETF_1192_ControlCharsInDescription()
    {
        // Entity Texture Features 1.19.2 (Fabric)
        // Real bug: literal 0x0A and 0x09 inside JSON string values
        var raw = "{\n" +
                  "  \"name\": \"Entity Texture Features\",\n" +
                  "  \"description\": \"Adds support.\nHas literal 0x0A here.\n- Random textures\n\tWith tab\",\n" +
                  "  \"version\": \"6.2.0\",\n" +
                  "  \"authors\": [{ \"name\": \"Traben\" }]\n" +
                  "}";

        var meta = await ReadFromFabricModJsonRawAsync(raw);

        Assert.NotNull(meta);
        Assert.Equal("Entity Texture Features", meta!.Name);
        Assert.Equal("6.2.0", meta.Version);
        Assert.Contains("Adds support.", meta.Description, StringComparison.Ordinal);
        Assert.Contains("Has literal 0x0A here.", meta.Description, StringComparison.Ordinal);
        Assert.Contains("With tab", meta.Description, StringComparison.Ordinal);
        Assert.Equal("Traben", meta.Authors![0]);
    }

    [Fact]
    public static async Task Fabric_VanillaTweaks_117_Minimal()
    {
        // Minimal mod with only name and version (like VanillaTweaks)
        var json = """
        {
          "name": "VanillaTweaks",
          "version": "1.0.0"
        }
        """;

        var meta = await ReadFromFabricModJsonAsync(json);

        Assert.NotNull(meta);
        Assert.Equal("VanillaTweaks", meta!.Name);
        Assert.Equal("1.0.0", meta.Version);
        Assert.Null(meta.Description);
        Assert.Null(meta.Authors);
    }

    [Fact]
    public static async Task Quilt_QSL_1201_Contributors()
    {
        // Quilt Standard Libraries (QSL) — quilt.mod.json with contributors
        var json = """
        {
          "name": "Quilt Standard Libraries",
          "version": "7.1.0",
          "description": "Standard libraries for the Quilt ecosystem",
          "authors": [
            { "name": "QuiltMC" },
            { "name": "unascribed" },
            { "name": "LambdAurora" }
          ]
        }
        """;

        var meta = await ReadFromQuiltModJsonAsync(json);

        Assert.NotNull(meta);
        Assert.Equal("Quilt Standard Libraries", meta!.Name);
        Assert.Equal("7.1.0", meta.Version);
        Assert.Equal("Standard libraries for the Quilt ecosystem", meta.Description);
        Assert.NotNull(meta.Authors);
        Assert.Equal(3, meta.Authors.Count);
        Assert.Contains("QuiltMC", meta.Authors);
        Assert.Contains("unascribed", meta.Authors);
        Assert.Contains("LambdAurora", meta.Authors);
    }

    [Fact]
    public static async Task Forge_JEI_1165_ModsToml()
    {
        // JEI for Forge 1.16.5 — META-INF/mods.toml with [[mods]] table
        var toml = """
        [[mods]]
          displayName = "Just Enough Items"
          description = "JEI is an item and recipe viewing mod for Minecraft"
          version = "7.8.0.1234"
          authors = "mezz"
        """;

        var meta = await ReadFromModsTomlAsync(toml);

        Assert.NotNull(meta);
        Assert.Equal("Just Enough Items", meta!.Name);
        Assert.Equal("7.8.0.1234", meta.Version);
        Assert.Equal("JEI is an item and recipe viewing mod for Minecraft", meta.Description);
        Assert.Equal(1, meta.Authors?.Count);
        Assert.Equal("mezz", meta.Authors![0]);
    }

    [Fact]
    public static async Task Forge_Embeddium_1201_Unicode()
    {
        // Embeddium for Forge 1.20.1 — mods.toml with unicode in description
        var toml = """
        [[mods]]
          displayName = "Embeddium"
          description = "Optimized rendering — improved renderer"
          version = "0.3.31"
          authors = "embeddedt & contributors"
        """;

        var meta = await ReadFromModsTomlAsync(toml);

        Assert.NotNull(meta);
        Assert.Equal("Embeddium", meta!.Name);
        Assert.Equal("0.3.31", meta.Version);
        Assert.Contains("Optimized", meta.Description, StringComparison.Ordinal);
        Assert.Contains("improved", meta.Description, StringComparison.Ordinal);
        Assert.Contains("contributors", meta.Authors![0], StringComparison.Ordinal);
    }

    [Fact]
    public static async Task NeoForge_NeoForgeApi_121_ModsToml()
    {
        // NeoForge API 1.21 — mods.toml with TWO [[mods]] tables (core + test)
        // Should return the first one
        var toml = """
        [[mods]]
          displayName = "NeoForge API"
          description = "Core API for NeoForge mods"
          version = "21.0.0"
          authors = "NeoForged"

        [[mods]]
          displayName = "NeoForge Test Suite"
          description = "Internal test mod, not for production use"
          version = "21.0.0"
          authors = "NeoForged"
        """;

        var meta = await ReadFromModsTomlAsync(toml);

        Assert.NotNull(meta);
        Assert.Equal("NeoForge API", meta!.Name);
        Assert.Equal("21.0.0", meta.Version);
        Assert.Equal("Core API for NeoForge mods", meta.Description);
        Assert.Equal("NeoForged", meta.Authors![0]);
    }

    [Fact]
    public static async Task ManifestMf_GenericMod_Fallback()
    {
        // Generic JAR with only MANIFEST.MF — fallback path
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("META-INF/MANIFEST.MF");
                await using (var writer = new StreamWriter(entry.Open()))
                {
                    await writer.WriteLineAsync("Manifest-Version: 1.0");
                    await writer.WriteLineAsync("Implementation-Title: My Custom Mod");
                    await writer.WriteLineAsync("Implementation-Version: 1.4.7");
                }
            }

            var result = await JarMetadataReader.ReadAsync(jarPath);

            Assert.NotNull(result);
            Assert.Equal("My Custom Mod", result!.Name);
            Assert.Equal("1.4.7", result.Version);
            Assert.Null(result.Description);
            Assert.Null(result.Authors);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    [Fact]
    public static async Task Fabric_Iris_1201_LongDescription()
    {
        // Iris 1.20.1 (Fabric) — long multiline description with line breaks
        var json = """
        {
          "name": "Iris",
          "version": "1.7.3",
          "description": "Iris is a modern shaders mod\nfor Minecraft intended to be compatible with\nOptiFine shader packs",
          "authors": [
            { "name": "coderbot" },
            { "name": "IMS" },
            { "name": "Justsnoopy30" },
            { "name": "X0nk" }
          ]
        }
        """;

        var meta = await ReadFromFabricModJsonAsync(json);

        Assert.NotNull(meta);
        Assert.Equal("Iris", meta!.Name);
        Assert.Equal("1.7.3", meta.Version);
        Assert.Contains("modern shaders", meta.Description, StringComparison.Ordinal);
        Assert.Equal(4, meta.Authors?.Count);
        Assert.Equal("coderbot", meta.Authors![0]);
        Assert.Equal("X0nk", meta.Authors[3]);
    }

    [Fact]
    public static async Task Fabric_DepthCues_1201_TabDescription()
    {
        // Tab (0x09) inside description — known edge case.
        // The tab is preserved in the parsed output (sanitization only fixes JSON,
        // it does not alter the actual content).
        var raw = "{\"name\": \"Depth Cues\", \"description\": \"Adds depth\tcues\", \"version\": \"1.1.0\"}";

        var meta = await ReadFromFabricModJsonRawAsync(raw);

        Assert.NotNull(meta);
        Assert.Equal("Depth Cues", meta!.Name);
        Assert.Equal("1.1.0", meta.Version);
        Assert.NotNull(meta.Description);
        Assert.Contains("Adds depth", meta.Description, StringComparison.Ordinal);
        Assert.Contains("cues", meta.Description, StringComparison.Ordinal);
        // Tab (0x09) survives round-trip (correct behaviour)
        Assert.Contains('\t', meta.Description);
    }

    // -- Helpers --------------------------------------------------------------

    private static async Task<JarMetadata?> ReadFromFabricModJsonAsync(string json)
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("fabric.mod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                    await writer.WriteAsync(json);
            }

            return await JarMetadataReader.ReadAsync(jarPath);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    private static async Task<JarMetadata?> ReadFromFabricModJsonRawAsync(string raw)
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("fabric.mod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                    await writer.WriteAsync(raw);
            }

            return await JarMetadataReader.ReadAsync(jarPath);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    private static async Task<JarMetadata?> ReadFromQuiltModJsonAsync(string json)
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("quilt.mod.json");
                await using (var writer = new StreamWriter(entry.Open()))
                    await writer.WriteAsync(json);
            }

            return await JarMetadataReader.ReadAsync(jarPath);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }

    private static async Task<JarMetadata?> ReadFromModsTomlAsync(string toml)
    {
        var jarPath = Path.GetTempFileName() + ".jar";
        try
        {
            using (var archive = ZipFile.Open(jarPath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("META-INF/mods.toml");
                await using (var writer = new StreamWriter(entry.Open()))
                    await writer.WriteAsync(toml);
            }

            return await JarMetadataReader.ReadAsync(jarPath);
        }
        finally
        {
            if (File.Exists(jarPath)) File.Delete(jarPath);
        }
    }
}
