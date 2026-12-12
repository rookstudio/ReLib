using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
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

    private const string ComponentIndex = "mmc-pack.json";
    private const string InstanceConfig = "instance.cfg";
    private const long MaxArchiveBytes = 8L * 1024 * 1024 * 1024;
    private const long MaxTotalBytes = 1L * 1024 * 1024 * 1024;
    private const long MaxEntryBytes = 256L * 1024 * 1024;
    private const long MaxManifestBytes = 8L * 1024 * 1024;
    private const int MaxArchiveEntries = 8_192;
    private const int MaxCompressionRatio = 1_000;
    private const string MinecraftUid = "net.minecraft";

    // The mapping components a loader derives from the game and itself. They are not roots: the
    // loader regenerates them, and pinning an old mapping from another machine would shadow the
    // one this install produces. Every other extra uid (org.lwjgl3, a jar patch, …) is a real pin
    // and travels as a root, so the consuming launcher can honour or refuse it explicitly.
    private static readonly IReadOnlySet<string> DerivedUids = new HashSet<string>(StringComparer.Ordinal)
    {
        "net.fabricmc.intermediary",
        "org.quiltmc.hashed",
    };

    // The two spellings Prism and MultiMC have used for the instance's game directory inside an
    // export. A file under either is a game file to stage as an override.
    private static readonly string[] GameRoots = ["minecraft/", ".minecraft/"];

    /// <summary>Inspects a Prism/MultiMC export without downloading or writing anything. A Prism
    /// instance carries no download manifest: its component list names the game and loader roots,
    /// and every file under its game directory becomes an override described by its own digest.
    /// Returns null when the archive is not a Prism/MultiMC export this inspector understands.</summary>
    public Task<ModpackInspection?> InspectAsync(
        string packPath, CancellationToken ct = default) => InspectFileAsync(packPath, ct);

    /// <summary>Pure inspection entry point, usable without the legacy download client.</summary>
    internal static async Task<ModpackInspection?> InspectFileAsync(
        string packPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packPath);
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(packPath))
            throw Invalid(packPath, "File not found.");

        var info = new FileInfo(packPath);
        if (info.Length > MaxArchiveBytes)
            throw Invalid(packPath, $"Archive exceeds the {MaxArchiveBytes} byte size limit.");

        ZipArchive? archive = null;
        try
        {
            archive = await ZipFile.OpenReadAsync(packPath, ct).ConfigureAwait(false);
            var indexEntry = archive.GetEntry(ComponentIndex);
            if (indexEntry is null)
                return null; // not a Prism/MultiMC export this inspector understands

            await ValidateEntriesAsync(packPath, archive, ct).ConfigureAwait(false);
            var index = await ReadIndexAsync(packPath, indexEntry, ct).ConfigureAwait(false);
            var roots = BuildRoots(packPath, index.Components);
            var name = await ReadInstanceNameAsync(packPath, archive, ct).ConfigureAwait(false)
                ?? "Prism Instance";
            var overrides = await CollectOverridesAsync(packPath, archive, ct).ConfigureAwait(false);

            return new ModpackInspection
            {
                Format = ImportPackFormat.MultiMc,
                Name = name,
                // Prism's format version stands in for a pack version the export never publishes.
                VersionId = index.FormatVersion.ToString(CultureInfo.InvariantCulture),
                InstanceId = PackExtractionCore.Slugify(name),
                Roots = roots,
                // A Prism instance declares no remote downloads: every file it carries is staged.
                Files = [],
                Overrides = overrides,
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ModpackImportException)
        {
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException
                                   or OverflowException or NotSupportedException)
        {
            throw new ModpackImportException(
                packPath, $"Invalid Prism/MultiMC archive: {ex.Message}", ex);
        }
        finally
        {
            if (archive != null)
                await archive.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task ValidateEntriesAsync(
        string packPath, ZipArchive archive, CancellationToken ct)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        var count = 0;
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > MaxArchiveEntries)
                throw Invalid(packPath, $"The archive has more than {MaxArchiveEntries} entries.");

            var path = ValidateArchivePath(packPath, entry.FullName);
            ValidateEntryType(packPath, entry);
            ValidateEntryBounds(packPath, entry);
            total = checked(total + entry.Length);
            if (total > MaxTotalBytes)
                throw Invalid(packPath, $"Archive expands beyond the {MaxTotalBytes} byte total limit.");

            var key = IsDirectory(entry) ? path[..^1] : path;
            if (!names.TryAdd(key, key))
                throw Invalid(packPath, $"Duplicate or case-colliding archive entries: {Display(key)}.");
        }
    }

    private static async Task<PrismPack> ReadIndexAsync(
        string packPath, ZipArchiveEntry entry, CancellationToken ct)
    {
        if (entry.Length > MaxManifestBytes)
            throw Invalid(packPath, $"'{ComponentIndex}' exceeds the {MaxManifestBytes}-byte limit.");

        var stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > MaxManifestBytes)
                    throw Invalid(packPath, $"'{ComponentIndex}' exceeds the {MaxManifestBytes}-byte limit.");
                await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
            }
            if (total != entry.Length)
                throw Invalid(packPath, $"'{ComponentIndex}' size changed while reading.");

            buffer.Position = 0;
            try
            {
                return await JsonSerializer.DeserializeAsync<PrismPack>(buffer, cancellationToken: ct)
                    .ConfigureAwait(false)
                    ?? throw Invalid(packPath, $"'{ComponentIndex}' is empty.");
            }
            catch (JsonException ex)
            {
                throw new ModpackImportException(
                    packPath, $"'{ComponentIndex}' is not valid JSON: {ex.Message}", ex);
            }
        }
    }

    private static IReadOnlyList<ModpackComponentRoot> BuildRoots(
        string packPath, IReadOnlyList<PrismComponent>? components)
    {
        var roots = new List<ModpackComponentRoot>();
        string? minecraft = null;
        foreach (var component in components ?? [])
        {
            if (string.IsNullOrWhiteSpace(component.Uid))
                continue;
            if (string.Equals(component.Uid, MinecraftUid, StringComparison.Ordinal))
            {
                minecraft = string.IsNullOrWhiteSpace(component.Version)
                    ? throw Invalid(packPath, "The Minecraft component has no version.")
                    : component.Version;
                continue;
            }
            if (DerivedUids.Contains(component.Uid))
                continue;
            if (string.IsNullOrWhiteSpace(component.Version))
                throw Invalid(packPath, $"Component '{component.Uid}' has no version.");
            roots.Add(new ModpackComponentRoot
            {
                Uid = component.Uid,
                Version = component.Version,
            });
        }

        if (minecraft is null)
            throw Invalid(packPath, "The pack declares no Minecraft version.");

        // Minecraft first, as every other root ordering expects.
        roots.Insert(0, new ModpackComponentRoot
        {
            Uid = MinecraftUid,
            Version = minecraft,
        });
        return roots.AsReadOnly();
    }

    private static async Task<string?> ReadInstanceNameAsync(
        string packPath, ZipArchive archive, CancellationToken ct)
    {
        var entry = archive.GetEntry(InstanceConfig);
        if (entry is null)
            return null;
        if (entry.Length > MaxManifestBytes)
            throw Invalid(packPath, $"'{InstanceConfig}' exceeds the {MaxManifestBytes}-byte limit.");

        var stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > MaxManifestBytes)
                    throw Invalid(packPath, $"'{InstanceConfig}' exceeds the {MaxManifestBytes}-byte limit.");
                await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
            }

            var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("name=", StringComparison.Ordinal))
                {
                    var value = trimmed["name=".Length..].Trim();
                    if (value.Length > 0)
                        return value;
                }
            }
            return null;
        }
    }

    private static async Task<IReadOnlyList<ModpackOverrideFile>> CollectOverridesAsync(
        string packPath, ZipArchive archive, CancellationToken ct)
    {
        var gameRoot = GameRoots.FirstOrDefault(root =>
            archive.Entries.Any(entry =>
                entry.FullName.StartsWith(root, StringComparison.Ordinal)));
        if (gameRoot is null)
            return [];

        var overrides = new List<ModpackOverrideFile>();
        var byTarget = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (IsDirectory(entry) ||
                !entry.FullName.StartsWith(gameRoot, StringComparison.Ordinal))
                continue;

            var relative = ValidateRelativePath(
                packPath, entry.FullName[gameRoot.Length..], "override");
            if (!byTarget.TryAdd(relative, relative))
                throw Invalid(packPath, $"Duplicate or case-colliding override target: {Display(relative)}.");

            overrides.Add(new ModpackOverrideFile
            {
                Path = relative,
                ArchiveEntry = entry.FullName,
                Size = entry.Length,
                Hashes = await HashEntryAsync(packPath, entry, ct).ConfigureAwait(false),
            });
        }

        overrides.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
        return overrides.AsReadOnly();
    }

    private static async Task<ModpackFileHashes> HashEntryAsync(
        string packPath, ZipArchiveEntry entry, CancellationToken ct)
    {
        var stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using var sha512 = IncrementalHash.CreateHash(HashAlgorithmName.SHA512);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                total = checked(total + read);
                if (total > entry.Length || total > MaxEntryBytes)
                    throw Invalid(packPath,
                        $"Archive entry expanded beyond its declared size: {Display(entry.FullName)}");
                sha1.AppendData(buffer, 0, read);
                sha256.AppendData(buffer, 0, read);
                sha512.AppendData(buffer, 0, read);
            }
            if (total != entry.Length)
                throw Invalid(packPath,
                    $"Archive entry size changed while inspecting: {Display(entry.FullName)}");

            return new ModpackFileHashes
            {
                Sha1 = Convert.ToHexStringLower(sha1.GetHashAndReset()),
                Sha256 = Convert.ToHexStringLower(sha256.GetHashAndReset()),
                Sha512 = Convert.ToHexStringLower(sha512.GetHashAndReset()),
            };
        }
    }

    private static string ValidateArchivePath(string packPath, string path)
    {
        if (string.IsNullOrEmpty(path) || path.IndexOf('\0', StringComparison.Ordinal) >= 0)
            throw Invalid(packPath, "Archive entry path is empty or contains NUL.");
        if (path.Contains('\\', StringComparison.Ordinal))
            throw Invalid(packPath, $"Archive entry path contains a backslash: {Display(path)}");
        if (path[0] == '/' || Path.IsPathRooted(path) || path.Contains(':', StringComparison.Ordinal))
            throw Invalid(packPath, $"Archive entry has an absolute path: {Display(path)}");

        var isDirectory = path[^1] == '/';
        var trimmed = isDirectory ? path[..^1] : path;
        if (trimmed.Length == 0 || trimmed.Split('/').Any(segment => segment is "" or "." or ".."))
            throw Invalid(packPath, $"Archive entry has an unsafe path: {Display(path)}");
        return isDirectory ? trimmed + "/" : trimmed;
    }

    private static string ValidateRelativePath(string packPath, string path, string source)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOf('\0', StringComparison.Ordinal) >= 0)
            throw Invalid(packPath, $"{source} path is empty or contains NUL.");
        if (path.Contains('\\', StringComparison.Ordinal))
            throw Invalid(packPath, $"{source} path contains a backslash: {Display(path)}");
        if (path[0] == '/' || Path.IsPathRooted(path) || path.Contains(':', StringComparison.Ordinal) ||
            path.Split('/').Any(segment => segment is "" or "." or ".."))
            throw Invalid(packPath, $"Unsafe {source} path: {Display(path)}");
        return path;
    }

    private static void ValidateEntryType(string packPath, ZipArchiveEntry entry)
    {
        const int DosReparsePoint = 0x0400;
        var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
        var dosAttributes = entry.ExternalAttributes & 0xFFFF;
        if ((dosAttributes & DosReparsePoint) != 0 ||
            unixType != 0 && unixType is not 0x8000 and not 0x4000)
            throw Invalid(packPath,
                $"Archive entry is a symbolic link or special file: {Display(entry.FullName)}");
        if (unixType == 0x4000 && !IsDirectory(entry))
            throw Invalid(packPath,
                $"Archive directory metadata conflicts with its path: {Display(entry.FullName)}");
        if (IsDirectory(entry) && entry.Length != 0)
            throw Invalid(packPath, $"Archive directory has file content: {Display(entry.FullName)}");
    }

    private static void ValidateEntryBounds(string packPath, ZipArchiveEntry entry)
    {
        if (entry.Length > MaxEntryBytes)
            throw Invalid(packPath,
                $"Archive entry exceeds the {MaxEntryBytes} byte limit: {Display(entry.FullName)}");
        if (entry.Length > 0 && (entry.CompressedLength == 0 ||
            entry.Length > checked(entry.CompressedLength * (long)MaxCompressionRatio)))
            throw Invalid(packPath,
                $"Archive entry exceeds the {MaxCompressionRatio}:1 compression ratio limit: {Display(entry.FullName)}");
    }

    private static bool IsDirectory(ZipArchiveEntry entry)
        => entry.FullName.Length > 0 && entry.FullName[^1] == '/';

    private static string Display(string value) => value.Replace("\0", "\\0", StringComparison.Ordinal);

    private static ModpackImportException Invalid(string packPath, string message) => new(packPath, message);

    private sealed record PrismPack
    {
        [JsonPropertyName("formatVersion")]
        public int FormatVersion { get; init; }

        [JsonPropertyName("components")]
        public IReadOnlyList<PrismComponent>? Components { get; init; }
    }

    private sealed record PrismComponent
    {
        [JsonPropertyName("uid")]
        public string? Uid { get; init; }

        [JsonPropertyName("version")]
        public string? Version { get; init; }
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
