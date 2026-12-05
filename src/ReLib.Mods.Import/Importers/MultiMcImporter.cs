using System.IO.Compression;
using System.Text.Json;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import.Importers;

/// <summary>Imports a MultiMC / Prism / PolyMC instance pack .zip.
/// Parses instance.cfg (INI-like), patches/*.json, and mmc-pack.json to extract
/// metadata, then copies game directories (mods/, config/, resourcepacks/, shaderpacks/).
/// Returns <see cref="ImportResult"/> without persisting anything (caller's responsibility).</summary>
public sealed class MultiMcImporter : IModpackImporter
{
    private readonly PackExtractionCore _core;

    /// <inheritdoc/>
    public ImportPackFormat? Format => ImportPackFormat.MultiMc;

    /// <summary>Create a MultiMC importer.</summary>
    /// <param name="http">HttpClient for file downloads if needed.</param>
    public MultiMcImporter(HttpClient http)
    {
        _core = new PackExtractionCore(http ?? throw new ArgumentNullException(nameof(http)));
    }

    /// <inheritdoc/>
    public async Task<ImportResult?> TryImportAsync(
        string packPath,
        string instanceDir,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(packPath))
            return null;

        using var archive = await ZipFile.OpenReadAsync(packPath, ct).ConfigureAwait(false);

        // ---- Parse metadata ----
        string? mcVersion = null;
        string? loaderType = null;
        var loader = "vanilla";
        string? name = null;
        var warnings = new List<string>();

        // Try instance.cfg first (primary MultiMC/Prism format). Prism creates two
        // config styles: classic packs carry MinecraftVersion/IntendedVersion here,
        // while managed (e.g. modrinth) packs keep that in mmc-pack.json and only
        // reference it. Whatever instance.cfg yields, fall back to mmc-pack.json
        // whenever the version is still unknown.
        var instanceCfg = archive.GetEntry("instance.cfg");
        if (instanceCfg != null)
        {
            var cfg = ParseInstanceCfg(instanceCfg);
            mcVersion = cfg.GetValueOrDefault("MinecraftVersion")
                        ?? cfg.GetValueOrDefault("IntendedVersion");
            name = cfg.GetValueOrDefault("name");

            // Determine loader from patches/
            (loader, loaderType) = DetectLoaderFromPatches(archive);

            // If patches didn't yield a loader, try instance.cfg itself
            if (loader == "vanilla")
            {
                if (cfg.TryGetValue("Loader", out var cfgLoader))
                {
                    (loader, loaderType) = ParseLoaderString(cfgLoader);
                }
            }
        }

        // The version (and loader) may only live in mmc-pack.json — for instance.cfg
        // files without MinecraftVersion/IntendedVersion (Prism-managed packs) or
        // when instance.cfg is absent altogether.
        if (string.IsNullOrWhiteSpace(mcVersion))
        {
            var mmcPackEntry = archive.GetEntry("mmc-pack.json");
            if (mmcPackEntry == null)
                return null; // Not a MultiMC pack

            (mcVersion, var packName, loader, loaderType) = ParseMmcPackJson(mmcPackEntry);
            // Prefer the explicit instance.cfg name, else the pack's own name.
            name ??= packName;
        }

        if (string.IsNullOrWhiteSpace(mcVersion))
            return null;

        // ---- Slugify name for instance ID ----
        name ??= "Imported Pack";
        var instanceId = PackExtractionCore.Slugify(name);

        // ---- Extract game directories (zip-slip guarded) ----
        // MultiMC/Prism packs keep the live game content under a `minecraft/` subdirectory,
        // with only instance.cfg / mmc-pack.json at the zip root. That folder *is* the whole
        // game directory — settings (options.txt, servers.dat), saves, world maps and root
        // resource packs included — so extract everything under it (or the zip root for
        // single-folder packs), skipping only transient junk.
        var contentRoot = archive.Entries
            .Any(e => e.FullName.StartsWith("minecraft/", StringComparison.OrdinalIgnoreCase))
            ? "minecraft/"
            : null;
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "logs", "crash-reports", "screenshots", ".mixin.out",
        };
        var extracted = _core.ExtractRootContent(packPath, instanceDir, excluded, warnings, contentRoot, ct);

        // Track mods for files under mods/
        var modsPrefix = Path.Combine(instanceDir, "mods") + Path.DirectorySeparatorChar;
        var mods = extracted
            .Where(p => p.StartsWith(modsPrefix, StringComparison.OrdinalIgnoreCase)
                        && p.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            .Select(p =>
            {
                var fileName = Path.GetFileName(p);
                return new Mod
                {
                    Id = $"multimc:{instanceId}:{fileName}",
                    Name = Path.GetFileNameWithoutExtension(fileName),
                    FileName = fileName,
                    Source = ModSource.Manual,
                };
            })
            .ToList();

        var summary = warnings.Count > 0
            ? "Imported with warnings: " + string.Join("; ", warnings)
            : "Imported successfully";

        return new ImportResult
        {
            InstanceId = instanceId,
            Name = name,
            McVersion = mcVersion,
            Loader = loader,
            LoaderVersion = loaderType,
            Mods = mods.AsReadOnly(),
            OverrideFiles = extracted.AsReadOnly(),
            Summary = summary,
        };
    }

    // ── Format knowledge ───────────────────────────────────────

    /// <summary>Parses an instance.cfg entry into key-value pairs (INI-like, quoted values trimmed).</summary>
    private static Dictionary<string, string> ParseInstanceCfg(ZipArchiveEntry entry)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StreamReader(entry.Open());

        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Trim();
            if (line.Length == 0 || line[0] == '#')
                continue;

            var eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0)
                continue;

            var key = line[..eq].Trim();
            var val = line[(eq + 1)..].Trim().Trim('"').Trim();
            result[key] = val;
        }

        return result;
    }

    /// <summary>Scans patches/ directory for JSON files that indicate a mod loader.</summary>
    private static (string Loader, string? Version) DetectLoaderFromPatches(ZipArchive archive)
    {
        var patchEntries = archive.Entries
            .Where(e => e.FullName.StartsWith("patches/", StringComparison.OrdinalIgnoreCase)
                        && e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var priority = new[]
        {
            ("net.fabricmc.fabric-loader", "fabric"),
            ("net.neoforged", "neoforge"),
            ("net.minecraftforge", "forge"),
            ("org.quiltmc.quilt-loader", "quilt"),
        };

        foreach (var (uid, loader) in priority)
        {
            var match = patchEntries.Find(
                e => Path.GetFileNameWithoutExtension(e.Name).Equals(uid, StringComparison.OrdinalIgnoreCase));

            if (match == null)
                continue;

            using var reader = new StreamReader(match.Open());
            var json = reader.ReadToEnd();

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            // Prism patch files carry the exact loader version in `version`; `name` is a display
            // label, not a reliable "Loader-Version" string.
            var version = root.TryGetProperty("version", out var versionEl)
                ? versionEl.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(version))
            {
                var name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                version = ParseLoaderString(name).Version;
            }

            return (loader, version);
        }

        return ("vanilla", null);
    }

    /// <summary>Parses a loader string (e.g. "Fabric-0.15.0", "Forge-47.0.0").</summary>
    private static (string Loader, string? Version) ParseLoaderString(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return ("vanilla", null);

        var dash = input.IndexOf('-', StringComparison.Ordinal);
        string prefix;
        string? version;

        if (dash > 0)
        {
            prefix = input[..dash];
            version = input[(dash + 1)..];
        }
        else
        {
            prefix = input;
            version = null;
        }

        var loader = prefix.ToLowerInvariant() switch
        {
            "fabric" => "fabric",
            "forge" => "forge",
            "neoforge" => "neoforge",
            "quilt" => "quilt",
            _ => "vanilla",
        };

        return (loader, version);
    }

    /// <summary>Parses mmc-pack.json, the fallback format when instance.cfg is absent.</summary>
    private static (string? McVersion, string? Name, string Loader, string? LoaderVersion) ParseMmcPackJson(ZipArchiveEntry entry)
    {
        using var reader = new StreamReader(entry.Open());
        var json = reader.ReadToEnd();

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string? mcVersion = null;
        var loader = "vanilla";
        string? loaderVersion = null;
        string? name = null;

        if (root.TryGetProperty("name", out var nameEl))
            name = nameEl.GetString();

        if (root.TryGetProperty("components", out var components) && components.ValueKind == JsonValueKind.Array)
        {
            foreach (var component in components.EnumerateArray())
            {
                var uid = component.TryGetProperty("uid", out var uidEl) ? uidEl.GetString() : null;
                var version = component.TryGetProperty("version", out var verEl) ? verEl.GetString() : null;

                if (string.IsNullOrEmpty(uid))
                    continue;

                if (uid == "net.minecraft")
                {
                    mcVersion = version;
                }
                else if (uid is "net.fabricmc.fabric-loader" or "net.fabricmc")
                {
                    loader = "fabric";
                    loaderVersion = version;
                }
                else if (uid == "net.neoforged")
                {
                    loader = "neoforge";
                    loaderVersion = version;
                }
                else if (uid == "net.minecraftforge")
                {
                    loader = "forge";
                    loaderVersion = version;
                }
                else if (uid is "org.quiltmc.quilt-loader" or "net.quiltmc")
                {
                    loader = "quilt";
                    loaderVersion = version;
                }
            }
        }

        return (mcVersion, name, loader, loaderVersion);
    }
}
