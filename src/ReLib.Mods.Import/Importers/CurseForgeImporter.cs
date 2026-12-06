using System.IO.Compression;
using System.Security.Cryptography;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Models;
using ReLib.Mods.Providers.CurseForge;

namespace ReLib.Mods.Import.Importers;

/// <summary>Imports a CurseForge modpack (ZIP with <c>manifest.json</c>).
/// Format: ZIP containing <c>manifest.json</c> + optional overrides directory. Every mod file is
/// resolved through the official CurseForge API and downloaded only from the returned
/// <c>downloadUrl</c>; an API key is therefore required. Files whose authors disabled third-party
/// distribution require a manual download. Manifest parsing, archive guards and class-id placement
/// are <see cref="CurseForgePackInspector"/>'s; this class only applies the resulting plan.</summary>
public sealed class CurseForgeImporter : IModpackImporter
{
    private readonly PackExtractionCore _core;
    private readonly CurseForgeModProvider? _provider;

    /// <inheritdoc/>
    public ImportPackFormat? Format => ImportPackFormat.CurseForge;

    /// <summary>Create a CurseForge importer.</summary>
    /// <param name="http">HttpClient for API requests and file downloads.</param>
    /// <param name="apiKey">CurseForge API key used to resolve official file metadata.
    /// A missing key produces <see cref="CurseForgeImportBlockedException"/> before downloading.</param>
    public CurseForgeImporter(HttpClient http, string? apiKey = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        _core = new PackExtractionCore(http);
        _provider = string.IsNullOrWhiteSpace(apiKey)
            ? null
            : new CurseForgeModProvider(apiKey, http);
    }

    /// <inheritdoc/>
    public async Task<ImportResult?> TryImportAsync(
        string packPath, string instanceDir,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!File.Exists(packPath))
            throw new ModpackImportException(packPath, "File not found.");

        var inspection = await CurseForgePackInspector
            .InspectAsync(packPath, new ProviderResolver(this, packPath), ct)
            .ConfigureAwait(false);
        if (inspection == null)
            return null;

        Directory.CreateDirectory(instanceDir);
        var mods = new List<Mod>();
        var written = new List<string>();
        var total = inspection.Files.Count + inspection.Overrides.Count;
        var processed = 0;

        try
        {
            foreach (var file in inspection.Files)
            {
                ct.ThrowIfCancellationRequested();
                var target = ConfinedTarget(packPath, instanceDir, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await _core.DownloadWithMirrorsAsync(file.Downloads, target, ct)
                    .ConfigureAwait(false);
                await VerifyAsync(packPath, target, file.Size, file.Hashes, ct).ConfigureAwait(false);
                written.Add(target);

                if (file.Path.StartsWith("mods/", StringComparison.OrdinalIgnoreCase))
                {
                    var fileName = Path.GetFileName(file.Path);
                    mods.Add(new Mod
                    {
                        Id = $"{ModSource.CurseForge}:{file.ProviderProjectId}",
                        Name = fileName,
                        FileName = fileName,
                        Source = ModSource.CurseForge,
                        ProjectId = file.ProviderProjectId,
                        FileId = file.ProviderVersionId,
                    });
                }

                processed++;
                Report(progress, processed, total);
            }

            foreach (var item in inspection.Overrides)
            {
                ct.ThrowIfCancellationRequested();
                var target = ConfinedTarget(packPath, instanceDir, item.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await ExtractEntryAsync(packPath, item, target, ct).ConfigureAwait(false);
                await VerifyAsync(packPath, target, item.Size, item.Hashes, ct).ConfigureAwait(false);
                written.Add(target);

                processed++;
                Report(progress, processed, total);
            }
        }
        catch
        {
            foreach (var path in written)
            {
                try { File.Delete(path); } catch { /* best effort */ }
            }

            throw;
        }

        progress?.Report(100);

        var minecraft = inspection.Roots
            .FirstOrDefault(root => string.Equals(root.Uid, "net.minecraft", StringComparison.Ordinal));
        var loader = inspection.Roots
            .FirstOrDefault(root => !string.Equals(root.Uid, "net.minecraft", StringComparison.Ordinal));

        return new ImportResult
        {
            InstanceId = inspection.InstanceId,
            Name = inspection.Name,
            McVersion = minecraft?.Version,
            Loader = loader is null ? null : LoaderName(loader.Uid),
            LoaderVersion = loader?.Version,
            Mods = mods.AsReadOnly(),
            OverrideFiles = inspection.Overrides.Select(item => item.Path).ToList().AsReadOnly(),
        };
    }

    private static void Report(IProgress<double>? progress, int processed, int total)
        => progress?.Report(total == 0 ? 100 : (double)processed / total * 100);

    private static async Task ExtractEntryAsync(
        string packPath, ModpackOverrideFile item, string target, CancellationToken ct)
    {
        using var archive = await ZipFile.OpenReadAsync(packPath, ct).ConfigureAwait(false);
        var entry = item.ArchiveEntry is null ? null : archive.GetEntry(item.ArchiveEntry);
        if (entry is null)
            throw new ModpackImportException(
                packPath, $"Override '{item.ArchiveEntry}' disappeared from the archive.");

        var source = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (source.ConfigureAwait(false))
        {
            var destination = new FileStream(
                target, FileMode.Create, FileAccess.Write, FileShare.None, 81920,
                FileOptions.Asynchronous);
            await using (destination.ConfigureAwait(false))
                await source.CopyToAsync(destination, ct).ConfigureAwait(false);
        }
    }

    private static async Task VerifyAsync(
        string packPath, string target, long size, ModpackFileHashes hashes, CancellationToken ct)
    {
        if (size >= 0 && new FileInfo(target).Length != size)
            throw new ModpackImportException(
                packPath, $"Downloaded '{Path.GetFileName(target)}' does not match its published size.");

        if (hashes.Sha1 is not null &&
            !await HashMatchesAsync(target, HashAlgorithmName.SHA1, hashes.Sha1, ct).ConfigureAwait(false))
            throw new ModpackImportException(
                packPath, $"Downloaded '{Path.GetFileName(target)}' does not match its SHA-1.");
        if (hashes.Sha256 is not null &&
            !await HashMatchesAsync(target, HashAlgorithmName.SHA256, hashes.Sha256, ct).ConfigureAwait(false))
            throw new ModpackImportException(
                packPath, $"Downloaded '{Path.GetFileName(target)}' does not match its SHA-256.");
        if (hashes.Sha512 is not null &&
            !await HashMatchesAsync(target, HashAlgorithmName.SHA512, hashes.Sha512, ct).ConfigureAwait(false))
            throw new ModpackImportException(
                packPath, $"Downloaded '{Path.GetFileName(target)}' does not match its SHA-512.");
    }

    private static async Task<bool> HashMatchesAsync(
        string path, HashAlgorithmName algorithm, string expected, CancellationToken ct)
    {
        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            using var hasher = IncrementalHash.CreateHash(algorithm);
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                hasher.AppendData(buffer, 0, read);
            var actual = Convert.ToHexStringLower(hasher.GetHashAndReset());
            return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string ConfinedTarget(string packPath, string instanceDir, string relativePath)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(instanceDir));
        var target = Path.GetFullPath(Path.Combine(root, relativePath));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var rootPrefix = Path.EndsInDirectorySeparator(root)
            ? root
            : root + Path.DirectorySeparatorChar;

        if (!target.Equals(root, comparison) && !target.StartsWith(rootPrefix, comparison))
            throw new ModpackImportException(packPath, $"Path escapes instance directory: {relativePath}");
        return target;
    }

    private static string LoaderName(string uid) => uid switch
    {
        "net.fabricmc.fabric-loader" => "fabric",
        "org.quiltmc.quilt-loader" => "quilt",
        "net.minecraftforge" => "forge",
        "net.neoforged" => "neoforge",
        "com.mumfrey.liteloader" => "liteloader",
        _ => uid,
    };

    private sealed class ProviderResolver(CurseForgeImporter importer, string packPath)
        : ICurseForgeFileResolver
    {
        public async Task<CurseForgeResolvedFile?> ResolveAsync(
            int projectId, int fileId, CancellationToken ct = default)
        {
            if (importer._provider is null)
                throw new CurseForgeImportBlockedException(
                    packPath, projectId, fileId, CurseForgeImportBlockReason.ApiKeyRequired);

            CurseForgeFileMetadata? file;
            try
            {
                file = await importer._provider
                    .GetFileMetadataAsync(projectId, fileId, ct)
                    .ConfigureAwait(false);
            }
            catch (ModProviderException ex)
            {
                throw new ModpackImportException(
                    packPath,
                    $"CurseForge could not resolve project {projectId}, file {fileId}: {ex.Message}",
                    ex);
            }

            if (file is null)
                throw new ModpackImportException(
                    packPath,
                    $"CurseForge returned no metadata for project {projectId}, file {fileId}.");
            if (string.IsNullOrWhiteSpace(file.DownloadUrl))
                throw new CurseForgeImportBlockedException(
                    packPath, projectId, fileId, CurseForgeImportBlockReason.NoDownloadUrl,
                    file.FileName);

            return new CurseForgeResolvedFile
            {
                FileName = file.FileName,
                DownloadUrl = file.DownloadUrl,
                Hashes = file.Hashes,
                ExactSize = file.ExactSize,
                ClassId = file.ClassId,
            };
        }
    }
}
