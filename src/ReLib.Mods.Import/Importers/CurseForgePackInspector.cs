using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Formats;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import.Importers;

/// <summary>Reads a CurseForge modpack archive into a pure <see cref="ModpackInspection"/>. Unlike
/// an mrpack, a CurseForge manifest does not describe its files: each one is only a
/// <c>projectID</c>/<c>fileID</c> pair, so the caller supplies an <see cref="ICurseForgeFileResolver"/>
/// backed by the keyed API. The archive's own override tree is staged from local bytes; the same
/// confinement, bounding and regular-file guards refuse a traversal, symlink, zip-bomb or oversized
/// entry before any file becomes a plan step.</summary>
public static class CurseForgePackInspector
{
    private const string ManifestName = "manifest.json";
    private const string DefaultOverrideRoot = "overrides";
    private const string MinecraftUid = "net.minecraft";

    private const long MaxArchiveBytes = 8L * 1024 * 1024 * 1024;
    private const long MaxTotalBytes = 1L * 1024 * 1024 * 1024;
    private const long MaxEntryBytes = 256L * 1024 * 1024;
    private const long MaxManifestBytes = 8L * 1024 * 1024;
    private const int MaxArchiveEntries = 8_192;
    private const int MaxCompressionRatio = 1_000;

    // CurseForge's class ids for the content kinds a client installs, and the loader directory
    // each lands in. Mods, an unknown class, or an unread class all land where a loader reads mods.
    private const int ResourcePacksClass = 12;
    private const int ShaderPacksClass = 6552;

    // A manifest's modLoaders entry is a "name-version" pair; the name maps to the component uid
    // the rest of the ecosystem already speaks.
    private static readonly IReadOnlyDictionary<string, string> LoaderUids =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["forge"] = "net.minecraftforge",
            ["fabric"] = "net.fabricmc.fabric-loader",
            ["quilt"] = "org.quiltmc.quilt-loader",
            ["neoforge"] = "net.neoforged",
            ["liteloader"] = "com.mumfrey.liteloader",
        };

    /// <summary>Inspects a CurseForge pack at <paramref name="packPath"/>. Returns null when the
    /// archive has no <c>manifest.json</c>; a manifest that is present but malformed is refused
    /// with a typed <see cref="ModpackImportException"/>.</summary>
    /// <param name="packPath">The pack archive.</param>
    /// <param name="resolver">The keyed API seam that turns each project/file pair into a file.</param>
    /// <param name="ct">Cancels the inspection.</param>
    public static async Task<ModpackInspection?> InspectAsync(
        string packPath,
        ICurseForgeFileResolver resolver,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packPath);
        ArgumentNullException.ThrowIfNull(resolver);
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
            var manifestEntry = archive.GetEntry(ManifestName);
            if (manifestEntry is null)
                return null;

            await ValidateEntriesAsync(packPath, archive, ct).ConfigureAwait(false);
            var manifest = await ReadManifestAsync(packPath, manifestEntry, ct).ConfigureAwait(false);
            if (!string.Equals(manifest.ManifestType, "minecraftModpack", StringComparison.Ordinal))
                throw Invalid(packPath,
                    $"'{ManifestName}' declares manifestType '{manifest.ManifestType}', not a Minecraft modpack.");

            var roots = BuildRoots(packPath, manifest);
            var downloadTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var files = await ResolveFilesAsync(
                packPath, manifest, resolver, downloadTargets, ct).ConfigureAwait(false);
            var overrides = await CollectOverridesAsync(
                packPath, archive, manifest, downloadTargets, ct).ConfigureAwait(false);

            var name = string.IsNullOrWhiteSpace(manifest.Name)
                ? "CurseForge Pack"
                : manifest.Name;
            return new ModpackInspection
            {
                Format = ImportPackFormat.CurseForge,
                Name = name,
                VersionId = manifest.Version ?? string.Empty,
                InstanceId = PackExtractionCore.Slugify(name),
                Roots = roots,
                Files = files,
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
                packPath, $"Invalid CurseForge pack: {ex.Message}", ex);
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

    private static async Task<CurseForgeManifest> ReadManifestAsync(
        string packPath, ZipArchiveEntry entry, CancellationToken ct)
    {
        if (entry.Length > MaxManifestBytes)
            throw Invalid(packPath,
                $"'{ManifestName}' exceeds the {MaxManifestBytes}-byte limit.");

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
                    throw Invalid(packPath,
                        $"'{ManifestName}' exceeds the {MaxManifestBytes}-byte limit.");
                await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
            }
            if (total != entry.Length)
                throw Invalid(packPath, $"'{ManifestName}' size changed while reading.");

            buffer.Position = 0;
            try
            {
                return await JsonSerializer.DeserializeAsync<CurseForgeManifest>(
                    buffer, cancellationToken: ct).ConfigureAwait(false)
                    ?? throw Invalid(packPath, $"'{ManifestName}' is empty.");
            }
            catch (JsonException ex)
            {
                throw new ModpackImportException(
                    packPath, $"'{ManifestName}' is not valid JSON: {ex.Message}", ex);
            }
        }
    }

    private static IReadOnlyList<ModpackComponentRoot> BuildRoots(
        string packPath, CurseForgeManifest manifest)
    {
        var version = manifest.Minecraft?.Version;
        if (string.IsNullOrWhiteSpace(version))
            throw Invalid(packPath, "The pack declares no Minecraft version.");

        var roots = new List<ModpackComponentRoot>
        {
            new() { Uid = MinecraftUid, Version = version },
        };
        var seen = new HashSet<(string Uid, string Version)>
        {
            (MinecraftUid, version),
        };

        foreach (var loader in manifest.Minecraft?.ModLoaders ?? [])
        {
            if (string.IsNullOrWhiteSpace(loader.Id))
                continue;
            var split = loader.Id.IndexOf('-', StringComparison.Ordinal);
            if (split <= 0 || split >= loader.Id.Length - 1)
                throw Invalid(packPath,
                    $"Loader '{loader.Id}' is not a recognized name-version pair.");
            var name = loader.Id[..split];
            var loaderVersion = loader.Id[(split + 1)..];
            if (!LoaderUids.TryGetValue(name, out var uid))
                throw Invalid(packPath, $"Unknown loader '{name}'.");
            if (seen.Add((uid, loaderVersion)))
            {
                roots.Add(new ModpackComponentRoot
                {
                    Uid = uid,
                    Version = loaderVersion,
                });
            }
        }

        return roots.AsReadOnly();
    }

    private static async Task<IReadOnlyList<ModpackDownloadFile>> ResolveFilesAsync(
        string packPath,
        CurseForgeManifest manifest,
        ICurseForgeFileResolver resolver,
        HashSet<string> downloadTargets,
        CancellationToken ct)
    {
        var files = new List<ModpackDownloadFile>(manifest.Files?.Count ?? 0);
        foreach (var file in manifest.Files ?? [])
        {
            ct.ThrowIfCancellationRequested();
            if (file.ProjectId <= 0 || file.FileId <= 0)
                throw Invalid(packPath,
                    $"File entry {file.ProjectId}/{file.FileId} has no numeric ids.");

            var resolved = await resolver.ResolveAsync(file.ProjectId, file.FileId, ct)
                .ConfigureAwait(false);
            if (resolved is null)
                throw Invalid(packPath,
                    $"CurseForge file {file.ProjectId}/{file.FileId} cannot be downloaded "
                    + "(the author opted out of third-party distribution).");

            var fileName = ValidateFileName(packPath, resolved.FileName, file.ProjectId, file.FileId);
            var downloadUrl = ValidateDownloadUrl(packPath, resolved.DownloadUrl, fileName);
            if (resolved.ExactSize < 0)
                throw Invalid(packPath,
                    $"CurseForge file '{fileName}' publishes a negative size.");
            var hashes = NormalizeHashes(packPath, fileName, resolved.Hashes);

            var target = DirectoryName(resolved.ClassId) + "/" + fileName;
            if (!downloadTargets.Add(target))
                throw Invalid(packPath, $"Duplicate file target '{Display(target)}'.");

            files.Add(new ModpackDownloadFile
            {
                Path = target,
                Downloads = [downloadUrl],
                Size = resolved.ExactSize,
                Hashes = hashes,
                Environment = new ModpackFileEnvironment(),
                ProviderProjectId = file.ProjectId.ToString(CultureInfo.InvariantCulture),
                ProviderVersionId = file.FileId.ToString(CultureInfo.InvariantCulture),
            });
        }

        files.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
        return files.AsReadOnly();
    }

    private static async Task<IReadOnlyList<ModpackOverrideFile>> CollectOverridesAsync(
        string packPath,
        ZipArchive archive,
        CurseForgeManifest manifest,
        HashSet<string> downloadTargets,
        CancellationToken ct)
    {
        var root = (string.IsNullOrWhiteSpace(manifest.Overrides)
            ? DefaultOverrideRoot
            : manifest.Overrides).Trim('/');
        if (root.Length == 0)
            throw Invalid(packPath, "The pack's override root is empty.");
        ValidateRelativePath(packPath, root, "override root");
        var prefix = root + "/";

        var overrides = new List<ModpackOverrideFile>();
        var byTarget = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (IsDirectory(entry) ||
                !entry.FullName.StartsWith(prefix, StringComparison.Ordinal))
                continue;

            var relative = ValidateRelativePath(
                packPath, entry.FullName[prefix.Length..], "override");
            if (downloadTargets.Contains(relative))
                throw Invalid(packPath,
                    $"Override target '{Display(relative)}' collides with a downloaded file.");
            if (!byTarget.TryAdd(relative, relative))
                throw Invalid(packPath,
                    $"Duplicate or case-colliding override target: {Display(relative)}.");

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

    private static string ValidateFileName(
        string packPath, string fileName, int projectId, int fileId)
    {
        if (string.IsNullOrWhiteSpace(fileName) ||
            fileName is "." or ".." ||
            fileName.Contains('/', StringComparison.Ordinal) ||
            fileName.Contains('\\', StringComparison.Ordinal) ||
            fileName.IndexOf('\0', StringComparison.Ordinal) >= 0)
            throw Invalid(packPath,
                $"CurseForge file {projectId}/{fileId} published an unsafe file name: {Display(fileName)}.");
        return fileName;
    }

    private static string ValidateDownloadUrl(
        string packPath, string downloadUrl, string fileName)
    {
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var url) ||
            url.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(url.UserInfo))
            throw Invalid(packPath,
                $"CurseForge file '{fileName}' has no usable HTTPS download.");
        return url.AbsoluteUri;
    }

    private static ModpackFileHashes NormalizeHashes(
        string packPath, string fileName, IReadOnlyDictionary<string, string> hashes)
    {
        string? sha1 = null;
        string? sha256 = null;
        string? sha512 = null;
        foreach (var (algorithm, value) in hashes)
        {
            switch (algorithm.ToLowerInvariant())
            {
                case "sha1":
                    sha1 = ValidateHash(packPath, fileName, value, 40, "SHA-1");
                    break;
                case "sha256":
                    sha256 = ValidateHash(packPath, fileName, value, 64, "SHA-256");
                    break;
                case "sha512":
                    sha512 = ValidateHash(packPath, fileName, value, 128, "SHA-512");
                    break;
                default:
                    break; // an algorithm the planner does not promise is ignored
            }
        }

        if (sha1 is null && sha256 is null && sha512 is null)
            throw Invalid(packPath,
                $"CurseForge file '{fileName}' publishes no supported digest.");
        return new ModpackFileHashes
        {
            Sha1 = sha1,
            Sha256 = sha256,
            Sha512 = sha512,
        };
    }

    private static string ValidateHash(
        string packPath, string fileName, string? value, int length, string name)
    {
        if (value is null || value.Length != length ||
            value.Any(ch => !Uri.IsHexDigit(ch)))
            throw Invalid(packPath,
                $"CurseForge file '{fileName}' publishes an invalid {name} digest.");
        return value.ToLowerInvariant();
    }

    private static string DirectoryName(int? classId) => classId switch
    {
        ResourcePacksClass => "resourcepacks",
        ShaderPacksClass => "shaderpacks",
        _ => "mods",
    };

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
        if (path[0] == '/' || Path.IsPathRooted(path) ||
            path.Contains(':', StringComparison.Ordinal))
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
}
