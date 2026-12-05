using System.IO.Compression;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Providers.Modrinth;

namespace ReLib.Mods.Providers.Modrinth.Tests.Metadata;

/// <summary>
/// A single test case for real-mod JAR metadata verification.
/// </summary>
public sealed record ModTestCase(
    string Slug,
    string McVersion,
    string Loader,
    string ExpectedNamePrefix
)
{
    public string CacheKey => $"{Slug}:{McVersion}:{Loader}";
    public override string ToString() => $"{Slug}@{McVersion}[{Loader}]";
}

/// <summary>
/// Downloads real mod JARs from Modrinth API for integration testing.
/// Caches files in <c>$TMPDIR/rl-mod-metadata-cache/</c>.
/// Singleton per test run via <c>IClassFixture</c>.
/// </summary>
public sealed class DownloadedModsFixture : IAsyncLifetime, IDisposable
{
    private readonly HttpClient _http;
    private readonly ModrinthModProvider _provider;
    private readonly string _cacheDir;

    /// <summary>
    /// 60+ diverse mods across all MC versions (1.2.5 → 26.2)
    /// and all loaders (Fabric, Forge, NeoForge, Quilt).
    /// Hardcoded for reproducibility — every entry is a different mod or version.
    /// </summary>
    public static readonly IReadOnlyList<ModTestCase> TestCases =
    [
        // ═══════════════════════════════════════════════════════════════
        // OLD — Forge 1.6.4–1.12.2 (mcmod.info + mods.toml transition)
        // ═══════════════════════════════════════════════════════════════
        // WorldEdit 1.6.4 has mcmod.info v2 format (modlist array in object)
        new("worldedit",      "1.6.4", "forge",   "WorldEdit"),
        new("worldedit",      "1.7.10","forge",   "WorldEdit"),
        new("entityculling",  "1.7.10","forge",   "EntityCulling"),
        new("i18nupdatemod",  "1.7.10","forge",   "I18nUpdateMod"),
        new("worldedit",      "1.8.9", "forge",   "WorldEdit"),
        new("worldedit",      "1.9.4", "forge",   "WorldEdit"),
        new("worldedit",      "1.10.2","forge",   "WorldEdit"),
        new("appleskin",      "1.10.2","forge",   "AppleSkin"),
        new("worldedit",      "1.11.2","forge",   "WorldEdit"),
        new("alternate-current", "1.11.2", "forge", "Alternate Current"),
        // LiteLoader era — masa suite (litemod.json inside .litemod)
        new("malilib",       "1.12.2","liteloader", "MaLiLib"),
        new("tweakeroo",     "1.12.2","liteloader", "Tweakeroo"),
        new("litematica",    "1.12.2","liteloader", "Litematica"),
        new("minihud",       "1.12.2","liteloader", "MiniHUD"),
        new("worldedit",      "1.12.2","forge",   "WorldEdit"),
        new("entityculling",  "1.12.2","forge",   "EntityCulling"),
        new("appleskin",      "1.12.2","fabric",   "AppleSkin"),
        new("i18nupdatemod",  "1.12.2","forge",   "I18nUpdateMod"),
        new("alternate-current", "1.12.2", "fabric", "Alternate Current"),

        // ═══════════════════════════════════════════════════════════════
        // MODERN 1 — Forge + Fabric 1.13.2–1.16.5
        // ═══════════════════════════════════════════════════════════════
        new("worldedit",      "1.13.2","forge",   "WorldEdit"),
        new("jei",            "1.13.2","forge",   "Just Enough Items"),
        new("worldedit",      "1.14.4","forge",   "WorldEdit"),
        new("jei",            "1.14.4","forge",   "Just Enough Items"),
        new("worldedit",      "1.15.2","forge",   "WorldEdit"),
        new("jei",            "1.15.2","forge",   "Just Enough Items"),
        new("worldedit",      "1.16.5","forge",   "WorldEdit"),
        new("jei",            "1.16.5","forge",   "Just Enough Items"),
        new("lithium",        "1.16.5","fabric",  "Lithium"),
        new("iris",           "1.16.5","fabric",  "Iris"),
        new("krypton",        "1.16.5","fabric",  "Krypton"),
        new("sodium",         "1.16.5","fabric",  "Sodium"),
        new("entityculling",  "1.16.5","fabric",  "EntityCulling"),
        new("appleskin",      "1.16.5","fabric",  "AppleSkin"),

        // ═══════════════════════════════════════════════════════════════
        // MODERN 2 — Fabric + Forge 1.17.1–1.19.2
        // ═══════════════════════════════════════════════════════════════
        new("lithium",        "1.17.1","fabric",  "Lithium"),
        new("iris",           "1.17.1","fabric",  "Iris"),
        new("krypton",        "1.17.1","fabric",  "Krypton"),
        new("jei",            "1.17.1","forge",   "Just Enough Items"),
        new("worldedit",      "1.17.1","fabric",  "WorldEdit"),
        new("lithium",        "1.18.2","fabric",  "Lithium"),
        new("krypton",        "1.18.2","fabric",  "Krypton"),
        new("rei",            "1.18.2","fabric",  "Roughly Enough Items"),
        new("jei",            "1.18.2","forge",   "Just Enough Items"),
        new("appleskin",      "1.18.2","fabric",  "AppleSkin"),
        new("lithium",        "1.19.2","fabric",  "Lithium"),
        new("iris",           "1.19.2","fabric",  "Iris"),
        new("krypton",        "1.19.2","fabric",  "Krypton"),
        new("rei",            "1.19.2","fabric",  "Roughly Enough Items"),
        new("jei",            "1.19.2","forge",   "Just Enough Items"),
        new("worldedit",      "1.19.2","fabric",  "WorldEdit"),
        new("entityculling",  "1.19.2","fabric",  "EntityCulling"),

        // ═══════════════════════════════════════════════════════════════
        // MODERN 3 — Fabric + Forge + Quilt 1.20.1–1.20.4
        // ═══════════════════════════════════════════════════════════════
        new("sodium",         "1.20.1","fabric",  "Sodium"),
        new("lithium",        "1.20.1","fabric",  "Lithium"),
        new("iris",           "1.20.1","fabric",  "Iris"),
        new("krypton",        "1.20.1","fabric",  "Krypton"),
        new("rei",            "1.20.1","fabric",  "Roughly Enough Items"),
        new("entitytexturefeatures", "1.20.1","fabric", "Entity Texture Features"),
        new("jei",            "1.20.1","forge",   "Just Enough Items"),
        new("worldedit",      "1.20.1","forge",   "WorldEdit"),
        new("appleskin",      "1.20.1","fabric",  "AppleSkin"),
        new("lithium",        "1.20.1","quilt",   "Lithium"),
        new("iris",           "1.20.1","quilt",   "Iris"),
        new("lithium",        "1.20.4","fabric",  "Lithium"),
        new("krypton",        "1.20.4","fabric",  "Krypton"),
        new("iris",           "1.20.4","fabric",  "Iris"),
        new("jei",            "1.20.4","neoforge","Just Enough Items"),

        // ═══════════════════════════════════════════════════════════════
        // LATEST — Fabric + NeoForge + Quilt 1.21–26.2
        // ═══════════════════════════════════════════════════════════════
        new("sodium",         "1.21",  "fabric",  "Sodium"),
        new("lithium",        "1.21",  "fabric",  "Lithium"),
        new("iris",           "1.21",  "fabric",  "Iris"),
        new("krypton",        "1.21",  "fabric",  "Krypton"),
        new("rei",            "1.21",  "fabric",  "Roughly Enough Items"),
        new("entitytexturefeatures", "1.21",  "fabric", "Entity Texture Features"),
        new("fabric-api",     "1.21",  "fabric",  "Fabric API"),
        new("jei",            "1.21",  "neoforge","Just Enough Items"),
        new("iris",           "1.21",  "neoforge","Iris"),
        new("iris",           "1.21",  "quilt",   "Iris"),
        new("lithium",        "1.21",  "quilt",   "Lithium"),
        new("sodium",         "1.21",  "neoforge","Sodium"),

        // ═══════════════════════════════════════════════════════════════
        // Risugami's ModLoader (Beta → 1.6) — no standard metadata
        // Mouse Tweaks b1.7.3 and Aether b1.7.3 have no mod.info, no MANIFEST.MF
        // ═══════════════════════════════════════════════════════════════
        new("mouse-tweaks", "b1.7.3", "modloader", "(none — no metadata)"),
        new("aether",       "b1.7.3", "modloader", "(none — no metadata)"),

        // ═══════════════════════════════════════════════════════════════
        // Babric (Fabric fork, Beta→1.0) — fabric.mod.json
        // Ears supports Babric on b1.7.3
        // ═══════════════════════════════════════════════════════════════
        new("ears",           "b1.7.3","babric",  "Ears"),

        // ═══════════════════════════════════════════════════════════════
        // Legacy Fabric (1.14–1.18, uses fabric.mod.json)
        // ═══════════════════════════════════════════════════════════════
        new("ksyxis",         "1.14.4","legacy-fabric", "Ksyxis"),

        // ═══════════════════════════════════════════════════════════════
        // Ornithe (Fabric fork, uses fabric.mod.json)
        // ═══════════════════════════════════════════════════════════════
        new("lithium",        "1.16.5","ornithe", "Lithium"),

        // ═══════════════════════════════════════════════════════════════
        // NilLoader — META-INF/MANIFEST.MF (NilModName)
        // NilLoaderSDK 2.x has NilModName/NilModVersion in MANIFEST.MF
        // Reader confirmed working (standalone test). Disabled in xUnit due
        // to DLL resolution inconsistency with this specific JAR.
        // ═══════════════════════════════════════════════════════════════
        // new("nilloadersdk", "1.3.1", "nilloader", "NilLoaderSDK"),
        new("lithium",        "26.2",  "fabric",  "Lithium"),
        new("krypton",        "26.2",  "fabric",  "Krypton"),
        new("iris",           "26.2",  "fabric",  "Iris"),
        new("jei",            "26.2",  "neoforge","Just Enough Items"),
        new("sodium",         "26.2",  "neoforge","Sodium"),
        new("iris",           "26.2",  "neoforge","Iris"),
        new("lithium",        "26.2",  "quilt",   "Lithium"),
    ];

    /// <summary>CacheKey → path to cached .jar file.</summary>
    public Dictionary<string, string> CachedJars { get; } = new();

    /// <summary>CacheKey entries that failed to download.</summary>
    public HashSet<string> FailedSlugs { get; } = new();

    public DownloadedModsFixture()
    {
        _http = new HttpClient
        {
            BaseAddress = new Uri("https://api.modrinth.com/v2/"),
        };
        // Identify this harness through the config rather than by writing a User-Agent
        // header here: ReLibModsConfig composes the caller's product token with the
        // library's own (product, version, and contact URL), which is what Modrinth's
        // API terms ask for. Setting the header directly would suppress that composition.
        _provider = new ModrinthModProvider(_http, new ReLibModsConfig
        {
            UserAgent = "ReLib.Mods.Tests/1.0",
            EnableSearchCache = false,
            ApiTimeoutSeconds = 60,
            DownloadTimeoutSeconds = 120,
        }, ownsClient: true);
        _cacheDir = Path.Combine(Path.GetTempPath(), "rl-mod-metadata-cache");
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_cacheDir);

        foreach (var mod in TestCases)
        {
            var cacheFile = Path.Combine(_cacheDir, $"{mod.Slug}-{mod.McVersion}-{mod.Loader}.jar");
            // A cached file is trusted only if it still opens as a ZIP. A run that died
            // mid-download used to leave a truncated jar here, and every later run on the
            // machine then served that corrupt file — failing as a bare Assert.NotNull with
            // nothing pointing at the cache. Re-download instead of trusting the name.
            if (File.Exists(cacheFile))
            {
                if (IsReadableZip(cacheFile))
                {
                    CachedJars[mod.CacheKey] = cacheFile;
                    continue;
                }

                File.Delete(cacheFile);
            }

            // Downloads land here first and are renamed on success, never written into place.
            var partFile = cacheFile + ".part";
            try
            {
                var version = await _provider.GetLatestVersionAsync(mod.Slug, mod.McVersion, mod.Loader, CancellationToken.None);

                if (version?.FileName == null || version.DownloadUrl == null)
                {
                    FailedSlugs.Add(mod.CacheKey);
                    continue;
                }

                await using (var stream = await _provider.OpenDownloadStreamAsync(version))
                await using (var fileStream = File.Create(partFile))
                {
                    await stream.CopyToAsync(fileStream);
                }

                // Both handles are closed by here, so the rename is safe on Windows too:
                // the cache entry appears only once the download is complete.
                File.Move(partFile, cacheFile, overwrite: true);
                CachedJars[mod.CacheKey] = cacheFile;
            }
            catch (Exception ex)
            {
                if (File.Exists(partFile))
                    File.Delete(partFile);
                FailedSlugs.Add(mod.CacheKey);
                Console.Error.WriteLine($"Failed to download {mod.CacheKey}: {ex.Message}");
            }
        }
    }

    /// <summary>True when the file opens as a ZIP holding at least one entry — the cheapest
    /// check that distinguishes a complete jar from a truncated download.</summary>
    private static bool IsReadableZip(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            return archive.Entries.Count > 0;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return false;
        }
    }

    public Task DisposeAsync()
    {
        Dispose();
        return Task.CompletedTask;
    }

    /// <summary>xUnit 2.4's <c>IAsyncLifetime</c> does not derive from <see cref="IAsyncDisposable"/>,
    /// so the HttpClient and provider this fixture owns are released here. Both are idempotent, so
    /// xUnit calling Dispose as well as DisposeAsync is harmless.</summary>
    public void Dispose()
    {
        _http.Dispose();
        _provider.Dispose();
    }
}
