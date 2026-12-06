using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Formats;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import.Importers;

/// <summary>Imports and purely inspects Modrinth modpack (<c>.mrpack</c>) archives.</summary>
public sealed class MrPackImporter : IModpackImporter
{
    private const long MaxArchiveBytes = 8L * 1024 * 1024 * 1024;
    private const long MaxTotalBytes = 1L * 1024 * 1024 * 1024;
    private const long MaxEntryBytes = 256L * 1024 * 1024;
    private const long MaxManifestBytes = 8L * 1024 * 1024;
    private const int MaxArchiveEntries = 8_192;
    private const int MaxCompressionRatio = 1_000;
    private readonly PackExtractionCore _core;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <inheritdoc/>
    public ImportPackFormat? Format => ImportPackFormat.MrPack;

    /// <param name="http">HttpClient used for fetching pack files during legacy import.</param>
    public MrPackImporter(HttpClient http)
    {
        _core = new PackExtractionCore(http ?? throw new ArgumentNullException(nameof(http)));
    }

    /// <inheritdoc/>
    public Task<ModpackInspection?> InspectAsync(
        string packPath, CancellationToken ct = default) => InspectFileAsync(packPath, ct);

    /// <summary>Inspects a pack without constructing an importer or owning an HTTP client. This is
    /// the entry point a governed launcher uses: inspection is pure, so it must not require the
    /// legacy download client the importer otherwise owns.</summary>
    internal static async Task<ModpackInspection?> InspectFileAsync(
        string packPath, CancellationToken ct = default)
    {
        var opened = await OpenAndInspectAsync(packPath, requireDownloadMirrors: true, ct)
            .ConfigureAwait(false);
        if (opened == null)
            return null;

        await using (opened.Archive.ConfigureAwait(false))
            return opened.Plan.Inspection;
    }

    private static async Task<OpenedPack?> OpenAndInspectAsync(
        string packPath, bool requireDownloadMirrors, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(packPath))
            throw new ModpackImportException(packPath, "File not found.");

        ZipArchive? archive = null;
        try
        {
            var info = new FileInfo(packPath);
            if (info.Length > MaxArchiveBytes)
                throw Invalid(packPath, $"Archive exceeds the {MaxArchiveBytes} byte size limit.");
            await ValidateCentralDirectoryAsync(packPath, info.Length, ct).ConfigureAwait(false);

            archive = await ZipFile.OpenReadAsync(packPath, ct).ConfigureAwait(false);
            var plan = await InspectArchiveAsync(packPath, archive, requireDownloadMirrors, ct)
                .ConfigureAwait(false);
            if (plan == null)
            {
                await archive.DisposeAsync().ConfigureAwait(false);
                return null;
            }

            return new OpenedPack(archive, plan);
        }
        catch (OperationCanceledException)
        {
            if (archive != null)
                await archive.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (ModpackImportException)
        {
            if (archive != null)
                await archive.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException
                                   or OverflowException or NotSupportedException)
        {
            if (archive != null)
                await archive.DisposeAsync().ConfigureAwait(false);
            throw new ModpackImportException(packPath, $"Invalid mrpack archive: {ex.Message}", ex);
        }
    }

    private static async Task ValidateCentralDirectoryAsync(
        string packPath, long archiveLength, CancellationToken ct)
    {
        const uint endSignature = 0x06054B50;
        const int endRecordLength = 22;
        const int maxCommentLength = ushort.MaxValue;
        var windowLength = (int)Math.Min(archiveLength, endRecordLength + maxCommentLength);
        if (windowLength < endRecordLength)
            throw Invalid(packPath, "Archive is too short to contain a ZIP directory.");

        var buffer = new byte[windowLength];
        var stream = new FileStream(
            packPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096,
            FileOptions.Asynchronous | FileOptions.RandomAccess);
        await using (stream.ConfigureAwait(false))
        {
            stream.Position = archiveLength - windowLength;
            await stream.ReadExactlyAsync(buffer, ct).ConfigureAwait(false);
        }

        var recordOffset = -1;
        for (var offset = buffer.Length - endRecordLength; offset >= 0; offset--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset, 4)) != endSignature)
                continue;
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset + 20, 2));
            if (offset + endRecordLength + commentLength == buffer.Length)
            {
                recordOffset = offset;
                break;
            }
        }
        if (recordOffset < 0)
            throw Invalid(packPath, "Archive has no valid ZIP end record.");

        var disk = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(recordOffset + 4, 2));
        var directoryDisk = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(recordOffset + 6, 2));
        var entriesOnDisk = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(recordOffset + 8, 2));
        var totalEntries = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(recordOffset + 10, 2));
        if (disk != 0 || directoryDisk != 0 || entriesOnDisk != totalEntries)
            throw Invalid(packPath, "Multi-disk ZIP archives are not supported.");
        if (totalEntries == ushort.MaxValue)
            throw Invalid(packPath, "ZIP64 archives are not supported for mrpack inspection.");
    }

    private static async Task<InspectionPlan?> InspectArchiveAsync(
        string packPath, ZipArchive archive, bool requireDownloadMirrors, CancellationToken ct)
    {
        if (archive.Entries.Count > MaxArchiveEntries)
            throw Invalid(packPath, $"Archive contains more than {MaxArchiveEntries} entries.");

        var archiveNames = new Dictionary<string, ArchivePath>(StringComparer.OrdinalIgnoreCase);
        var overrides = new List<OverridePlan>();
        ZipArchiveEntry? manifest = null;
        long totalBytes = 0;

        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            var path = ValidateArchivePath(packPath, entry.FullName);
            var isDirectory = IsDirectory(entry);
            ValidateEntryType(packPath, entry);
            AddArchivePath(packPath, archiveNames, path, isDirectory);
            ValidateEntryBounds(packPath, entry);

            totalBytes = checked(totalBytes + entry.Length);
            if (totalBytes > MaxTotalBytes)
                throw Invalid(packPath, $"Archive expands beyond the {MaxTotalBytes} byte total limit.");

            if (path == "modrinth.index.json")
            {
                if (isDirectory)
                    throw Invalid(packPath, "modrinth.index.json must be a regular file.");
                manifest = entry;
            }
            else if (!isDirectory && TryClassifyOverride(path, out var relativePath, out var isClient))
            {
                overrides.Add(new OverridePlan(entry, relativePath, isClient));
            }
        }

        if (manifest == null)
            return null;

        ValidateCaseHierarchy(packPath, archiveNames);
        if (manifest.Length > MaxManifestBytes)
            throw Invalid(packPath, "modrinth.index.json exceeds the manifest size limit.");

        var index = await ReadManifestAsync(packPath, manifest, ct).ConfigureAwait(false);
        if (index == null || string.IsNullOrWhiteSpace(index.Game) ||
            !string.Equals(index.Game, "minecraft", StringComparison.Ordinal))
            return null;

        return await BuildInspectionAsync(packPath, index, overrides, requireDownloadMirrors, ct)
            .ConfigureAwait(false);
    }

    private static async Task<MrPackIndex?> ReadManifestAsync(
        string packPath, ZipArchiveEntry manifest, CancellationToken ct)
    {
        var stream = await manifest.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            try
            {
                // The ZIP central directory's Length is attacker-controlled metadata. Read
                // through a bounded buffer so a small declared length cannot hide a multi-GB
                // deflate payload that JsonSerializer would otherwise buffer whole.
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                var total = 0L;
                int read;
                while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxManifestBytes)
                        throw Invalid(packPath, "modrinth.index.json exceeds the manifest size limit.");
                    await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
                }

                if (total != manifest.Length)
                    throw Invalid(packPath, "modrinth.index.json size changed while reading.");

                buffer.Position = 0;
                return await JsonSerializer.DeserializeAsync<MrPackIndex>(
                    buffer, JsonOptions, ct).ConfigureAwait(false);
            }
            catch (JsonException ex)
            {
                throw new ModpackImportException(
                    packPath, $"Invalid mrpack manifest: {ex.Message}", ex);
            }
        }
    }

    private static async Task<InspectionPlan> BuildInspectionAsync(
        string packPath, MrPackIndex index, List<OverridePlan> overrides,
        bool requireDownloadMirrors, CancellationToken ct)
    {
        ValidateIndex(packPath, index);
        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<ModpackDownloadFile>(index.Files!.Count);

        foreach (var file in index.Files)
        {
            ct.ThrowIfCancellationRequested();
            var path = ValidateRelativePath(packPath, file.Path!, "manifest file");
            AddTarget(packPath, targets, path, $"manifest file '{file.Path}'");
            ValidateDownload(packPath, file, requireDownloadMirrors);

            var environment = MapEnvironment(packPath, file.Environment);
            if (environment.Client == ModpackSideRequirement.Unsupported)
                continue; // server-only/plugin file: installing it into a client instance is wrong

            files.Add(new ModpackDownloadFile
            {
                Path = path,
                Downloads = file.Downloads!.ToArray(),
                Size = file.FileSize,
                Hashes = new ModpackFileHashes
                {
                    Sha1 = NormalizeHash(packPath, file.Hashes!.Sha1, 40, "SHA-1"),
                    Sha256 = NormalizeHash(packPath, file.Hashes.Sha256, 64, "SHA-256"),
                    Sha512 = NormalizeHash(packPath, file.Hashes.Sha512, 128, "SHA-512"),
                },
                Environment = environment,
            });
        }

        // client-overrides win over the shared overrides root for the same target, exactly as the
        // format defines; a collision within one root is a duplicate and refused.
        var selectedOverrides = new Dictionary<string, OverridePlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in overrides)
        {
            if (selectedOverrides.TryGetValue(item.TargetPath, out var existing))
            {
                if (existing.IsClient == item.IsClient)
                    throw Invalid(packPath,
                        $"Duplicate override target '{Display(item.TargetPath)}' in '{Display(item.Entry.FullName)}'.");
                if (item.IsClient)
                    selectedOverrides[item.TargetPath] = item;
                continue;
            }
            selectedOverrides[item.TargetPath] = item;
        }

        var overrideFiles = new List<ModpackOverrideFile>(selectedOverrides.Count);
        foreach (var item in selectedOverrides.Values
                     .OrderBy(item => item.TargetPath, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            AddTarget(packPath, targets, item.TargetPath, $"override '{item.Entry.FullName}'");
            var stream = await item.Entry.OpenAsync(ct).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var hashes = await HashAsync(
                    packPath, item.Entry.FullName, stream, item.Entry.Length, ct).ConfigureAwait(false);
                overrideFiles.Add(new ModpackOverrideFile
                {
                    Path = item.TargetPath,
                    ArchiveEntry = item.Entry.FullName,
                    Size = item.Entry.Length,
                    Hashes = hashes,
                });
            }
        }

        files.Sort((left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
        var inspection = new ModpackInspection
        {
            Format = ImportPackFormat.MrPack,
            Name = index.Name!,
            VersionId = index.VersionId!,
            InstanceId = PackExtractionCore.Slugify(index.Name!),
            Roots = BuildRoots(index.Dependencies!),
            Files = files.AsReadOnly(),
            Overrides = overrideFiles.AsReadOnly(),
            Summary = index.Summary,
        };
        return new InspectionPlan(inspection, overrides
            .OrderBy(item => item.TargetPath, StringComparer.Ordinal).ToArray());
    }

    /// <inheritdoc/>
    public async Task<ImportResult?> TryImportAsync(
        string packPath, string instanceDir,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var opened = await OpenAndInspectAsync(packPath, requireDownloadMirrors: false, ct)
            .ConfigureAwait(false);
        if (opened == null)
            return null;

        await using (opened.Archive.ConfigureAwait(false))
        {
            var inspection = opened.Plan.Inspection;
            Directory.CreateDirectory(instanceDir);
            var mods = new List<Mod>();
            var imported = new List<string>();
            var processed = 0;

            foreach (var file in inspection.Files)
            {
                ct.ThrowIfCancellationRequested();
                var target = ConfinedTarget(packPath, instanceDir, file.Path);
                var installed = await ApplyLegacyDownloadAsync(file, target, ct).ConfigureAwait(false);
                if (installed && file.Path.StartsWith("mods/", StringComparison.OrdinalIgnoreCase))
                {
                    var fileName = Path.GetFileName(file.Path);
                    mods.Add(new Mod
                    {
                        Id = $"manual:{fileName}",
                        Name = Path.GetFileNameWithoutExtension(fileName),
                        FileName = fileName,
                        Source = ModSource.MrPack,
                        Sha1 = file.Hashes.Sha1,
                        Sha512 = file.Hashes.Sha512,
                    });
                }
                else if (installed)
                {
                    imported.Add(file.Path);
                }

                processed++;
                progress?.Report((double)processed / Math.Max(inspection.Files.Count, 1) * 90);
            }

            foreach (var item in opened.Plan.Overrides)
            {
                ct.ThrowIfCancellationRequested();
                var target = ConfinedTarget(packPath, instanceDir, item.TargetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var temporary = target + $".{Guid.NewGuid():N}.tmp";
                try
                {
                    var source = await item.Entry.OpenAsync(ct).ConfigureAwait(false);
                    await using (source.ConfigureAwait(false))
                    {
                        var destination = new FileStream(
                            temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
                            FileOptions.Asynchronous);
                        await using (destination.ConfigureAwait(false))
                            await CopyBoundedAsync(source, destination, item.Entry.Length, ct)
                                .ConfigureAwait(false);
                    }
                    File.Move(temporary, target, overwrite: true);
                }
                catch
                {
                    try { File.Delete(temporary); } catch { /* best effort */ }
                    throw;
                }
                imported.Add(target);
            }

            progress?.Report(100);
            var minecraft = inspection.Roots.Single(root => root.Uid == "net.minecraft");
            var loader = inspection.Roots.FirstOrDefault(root => root.Uid != "net.minecraft");
            return new ImportResult
            {
                InstanceId = inspection.InstanceId,
                Name = inspection.Name,
                McVersion = minecraft.Version,
                Loader = LoaderName(loader?.Uid),
                LoaderVersion = loader?.Version,
                Mods = mods.AsReadOnly(),
                OverrideFiles = imported.AsReadOnly(),
                Summary = inspection.Summary,
            };
        }
    }

    private async Task<bool> ApplyLegacyDownloadAsync(
        ModpackDownloadFile file, string target, CancellationToken ct)
    {
        if (file.Path.StartsWith("mods/", StringComparison.OrdinalIgnoreCase))
        {
            if (file.Hashes.Sha1 != null && File.Exists(target))
            {
                var existingHash = await PackExtractionCore.ComputeSha1Async(target, ct)
                    .ConfigureAwait(false);
                if (string.Equals(existingHash, file.Hashes.Sha1, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            try
            {
                await _core.DownloadWithMirrorsAsync(file.Downloads, target, ct).ConfigureAwait(false);
                if (await VerifyDownloadAsync(file, target, ct).ConfigureAwait(false))
                    return true;
                TryDelete(target);
                return false;
            }
            catch (ModpackImportException)
            {
                return false;
            }
        }

        try
        {
            await _core.DownloadWithMirrorsAsync(file.Downloads, target, ct).ConfigureAwait(false);
            if (!await VerifyDownloadAsync(file, target, ct).ConfigureAwait(false))
                throw new ModpackImportException(target,
                    $"Downloaded bytes do not match the declared hash for '{file.Path}'.");
        }
        catch (ModpackImportException)
        {
            TryDelete(target);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, [], ct).ConfigureAwait(false);
        }
        return true;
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
        if (path[0] == '/' || Path.IsPathRooted(path) ||
            path.Contains(':', StringComparison.Ordinal) ||
            path.Split('/').Any(segment => segment is "" or "." or ".."))
            throw Invalid(packPath, $"Unsafe {source} path: {Display(path)}");
        return path;
    }

    private static void AddArchivePath(
        string packPath, Dictionary<string, ArchivePath> paths,
        string path, bool isDirectory)
    {
        var collisionKey = isDirectory ? path[..^1] : path;
        if (paths.TryGetValue(collisionKey, out var existing))
            throw Invalid(packPath,
                $"Duplicate or case-colliding archive entries: '{Display(existing.Path)}' and '{Display(path)}'.");

        foreach (var parent in ParentPaths(collisionKey))
        {
            if (paths.TryGetValue(parent, out var parentEntry) && !parentEntry.IsDirectory)
                throw Invalid(packPath,
                    $"Archive file and child entry collide: '{Display(parentEntry.Path)}' and '{Display(path)}'.");
        }

        if (!isDirectory)
        {
            var prefix = collisionKey + "/";
            var child = paths.Values.FirstOrDefault(item =>
                item.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (child != null)
                throw Invalid(packPath,
                    $"Archive file and child entry collide: '{Display(path)}' and '{Display(child.Path)}'.");
        }
        paths.Add(collisionKey, new ArchivePath(collisionKey, path, isDirectory));
    }

    private static IEnumerable<string> ParentPaths(string path)
    {
        var slash = path.IndexOf('/', StringComparison.Ordinal);
        while (slash >= 0)
        {
            yield return path[..slash];
            slash = path.AsSpan(slash + 1).IndexOf('/') is var next && next >= 0
                ? slash + 1 + next
                : -1;
        }
    }

    private static void ValidateCaseHierarchy(
        string packPath, Dictionary<string, ArchivePath> paths)
    {
        var segments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in paths.Values.OrderBy(value => value.Key, StringComparer.Ordinal))
        {
            var parts = item.Key.Split('/');
            var current = new StringBuilder();
            foreach (var part in parts)
            {
                if (current.Length > 0)
                    current.Append('/');
                current.Append(part);
                var key = current.ToString();
                if (segments.TryGetValue(key, out var existing) && existing != key)
                    throw Invalid(packPath,
                        $"Case-colliding archive hierarchy: '{Display(existing)}' and '{Display(key)}'.");
                segments.TryAdd(key, key);
            }
        }
    }

    private static void ValidateEntryType(string packPath, ZipArchiveEntry entry)
    {
        const int DosReparsePoint = 0x0400;
        var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
        var dosAttributes = entry.ExternalAttributes & 0xFFFF;
        if ((dosAttributes & DosReparsePoint) != 0 ||
            unixType != 0 && unixType is not 0x8000 and not 0x4000)
            throw Invalid(packPath, $"Archive entry is a symbolic link or special file: {Display(entry.FullName)}");
        if (unixType == 0x4000 && !IsDirectory(entry))
            throw Invalid(packPath, $"Archive directory metadata conflicts with its path: {Display(entry.FullName)}");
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
        {
            throw Invalid(packPath,
                $"Archive entry exceeds the {MaxCompressionRatio}:1 compression ratio limit: {Display(entry.FullName)}");
        }
    }

    private static bool IsDirectory(ZipArchiveEntry entry)
        => entry.FullName.Length > 0 && entry.FullName[^1] == '/';

    private static bool TryClassifyOverride(
        string path, out string relativePath, out bool isClient)
    {
        const string shared = "overrides/";
        const string client = "client-overrides/";
        if (path.StartsWith(client, StringComparison.Ordinal) && path.Length > client.Length)
        {
            relativePath = path[client.Length..];
            isClient = true;
            return true;
        }
        if (path.StartsWith(shared, StringComparison.Ordinal) && path.Length > shared.Length)
        {
            relativePath = path[shared.Length..];
            isClient = false;
            return true;
        }
        relativePath = string.Empty;
        isClient = false;
        return false;
    }

    private static void ValidateIndex(string packPath, MrPackIndex index)
    {
        if (index.FormatVersion != 1)
            throw Invalid(packPath,
                $"Unsupported mrpack formatVersion {index.FormatVersion}; only 1 is understood.");
        if (string.IsNullOrWhiteSpace(index.Name) || string.IsNullOrWhiteSpace(index.VersionId))
            throw Invalid(packPath, "Pack name and versionId are required.");
        if (index.Dependencies == null || string.IsNullOrWhiteSpace(index.Dependencies.Minecraft))
            throw Invalid(packPath, "Minecraft dependency is required.");
        if (index.Files == null)
            throw Invalid(packPath, "Manifest files are required.");

        var loaders = new[]
        {
            index.Dependencies.FabricLoader, index.Dependencies.Forge,
            index.Dependencies.NeoForge, index.Dependencies.QuiltLoader,
        }.Count(value => !string.IsNullOrWhiteSpace(value));
        if (loaders > 1)
            throw Invalid(packPath, "A pack may declare at most one mod loader.");
    }

    private static void ValidateDownload(
        string packPath, MrPackFile file, bool requireDownloadMirrors)
    {
        if (file.Hashes == null || file.Downloads == null)
            throw Invalid(packPath, $"File has incomplete metadata: {Display(file.Path ?? "<missing>")}");
        if (file.FileSize < 0)
            throw Invalid(packPath, $"File size cannot be negative: {Display(file.Path ?? "<missing>")}");
        if (requireDownloadMirrors && file.Downloads.Count == 0)
            throw Invalid(packPath, $"File has no download mirrors: {Display(file.Path ?? "<missing>")}");
        foreach (var value in file.Downloads)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(uri.UserInfo))
                throw Invalid(packPath, $"File has an invalid HTTPS download URL: {Display(file.Path ?? "<missing>")}");
        }
        if (file.Hashes.Sha1 == null && file.Hashes.Sha256 == null && file.Hashes.Sha512 == null)
            throw Invalid(packPath, $"File has no supported content hash: {Display(file.Path ?? "<missing>")}");
    }

    private static void AddTarget(
        string packPath, Dictionary<string, string> targets, string path, string source)
    {
        if (targets.TryGetValue(path, out var existing))
            throw Invalid(packPath,
                $"Duplicate or case-colliding target '{Display(path)}' from {existing} and {source}.");

        foreach (var parent in ParentPaths(path))
        {
            if (targets.TryGetValue(parent, out existing))
                throw Invalid(packPath,
                    $"File target and child target collide: '{Display(parent)}' from {existing} and {source}.");
        }

        var prefix = path + "/";
        var child = targets.FirstOrDefault(item =>
            item.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        if (child.Key != null)
            throw Invalid(packPath,
                $"File target and child target collide: '{Display(path)}' from {source} and {child.Value}.");
        targets.Add(path, source);
    }

    private static string? NormalizeHash(
        string packPath, string? hash, int length, string name)
    {
        if (hash == null)
            return null;
        if (hash.Length != length || hash.Any(ch => !Uri.IsHexDigit(ch)))
            throw Invalid(packPath, $"Invalid {name} hash in manifest.");
        return hash.ToLowerInvariant();
    }

    private static ModpackFileEnvironment MapEnvironment(
        string packPath, MrPackEnvironment? environment) => new()
        {
            Client = ParseSide(packPath, environment?.Client ?? "required"),
            Server = ParseSide(packPath, environment?.Server ?? "required"),
        };

    private static ModpackSideRequirement ParseSide(string packPath, string value)
        => value.ToLowerInvariant() switch
        {
            "required" => ModpackSideRequirement.Required,
            "optional" => ModpackSideRequirement.Optional,
            "unsupported" => ModpackSideRequirement.Unsupported,
            _ => throw Invalid(packPath, $"Unknown environment requirement: {value}"),
        };

    private static IReadOnlyList<ModpackComponentRoot> BuildRoots(MrPackDependencies dependencies)
    {
        var result = new List<ModpackComponentRoot>
        {
            new() { Uid = "net.minecraft", Version = dependencies.Minecraft! },
        };
        if (!string.IsNullOrWhiteSpace(dependencies.FabricLoader))
            result.Add(new() { Uid = "net.fabricmc.fabric-loader", Version = dependencies.FabricLoader });
        else if (!string.IsNullOrWhiteSpace(dependencies.Forge))
            result.Add(new() { Uid = "net.minecraftforge", Version = dependencies.Forge });
        else if (!string.IsNullOrWhiteSpace(dependencies.NeoForge))
            result.Add(new() { Uid = "net.neoforged", Version = dependencies.NeoForge });
        else if (!string.IsNullOrWhiteSpace(dependencies.QuiltLoader))
            result.Add(new() { Uid = "org.quiltmc.quilt-loader", Version = dependencies.QuiltLoader });
        return result.AsReadOnly();
    }

    private static async Task<ModpackFileHashes> HashAsync(
        string packPath, string name, Stream stream, long expectedLength, CancellationToken ct)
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
            if (total > expectedLength || total > MaxEntryBytes)
                throw Invalid(packPath, $"Archive entry expanded beyond its declared size: {Display(name)}");
            sha1.AppendData(buffer, 0, read);
            sha256.AppendData(buffer, 0, read);
            sha512.AppendData(buffer, 0, read);
        }
        if (total != expectedLength)
            throw Invalid(packPath, $"Archive entry size changed while inspecting: {Display(name)}");
        return new ModpackFileHashes
        {
            Sha1 = Convert.ToHexStringLower(sha1.GetHashAndReset()),
            Sha256 = Convert.ToHexStringLower(sha256.GetHashAndReset()),
            Sha512 = Convert.ToHexStringLower(sha512.GetHashAndReset()),
        };
    }

    private static async Task CopyBoundedAsync(
        Stream source, Stream destination, long expectedLength, CancellationToken ct)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total = checked(total + read);
            if (total > expectedLength || total > MaxEntryBytes)
                throw new InvalidDataException("Archive entry expanded beyond its validated size.");
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
        if (total != expectedLength)
            throw new InvalidDataException("Archive entry size changed while applying the pack.");
    }

    private static async Task<bool> VerifyDownloadAsync(
        ModpackDownloadFile file, string target, CancellationToken ct)
    {
        if (!File.Exists(target))
            return false;
        if (file.Size > 0 && new FileInfo(target).Length != file.Size)
            return false;
        if (file.Hashes.Sha1 != null)
        {
            var actual = await PackExtractionCore.ComputeSha1Async(target, ct).ConfigureAwait(false);
            if (!string.Equals(actual, file.Hashes.Sha1, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        if (file.Hashes.Sha256 != null)
        {
            var actual = await ComputeHashAsync(target, HashAlgorithmName.SHA256, ct).ConfigureAwait(false);
            if (!string.Equals(actual, file.Hashes.Sha256, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        if (file.Hashes.Sha512 != null)
        {
            var actual = await ComputeHashAsync(target, HashAlgorithmName.SHA512, ct).ConfigureAwait(false);
            if (!string.Equals(actual, file.Hashes.Sha512, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static async Task<string> ComputeHashAsync(
        string path, HashAlgorithmName algorithm, CancellationToken ct)
    {
        var stream = File.OpenRead(path);
        await using (stream.ConfigureAwait(false))
        {
            using var hasher = IncrementalHash.CreateHash(algorithm);
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                hasher.AppendData(buffer, 0, read);
            return Convert.ToHexStringLower(hasher.GetHashAndReset());
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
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
            throw Invalid(packPath, $"Path escapes instance directory: {Display(relativePath)}");
        return target;
    }

    private static string? LoaderName(string? uid) => uid switch
    {
        "net.fabricmc.fabric-loader" => "fabric",
        "net.minecraftforge" => "forge",
        "net.neoforged" => "neoforge",
        "org.quiltmc.quilt-loader" => "quilt",
        _ => null,
    };

    private static string Display(string value) => value.Replace("\0", "\\0", StringComparison.Ordinal);

    private static ModpackImportException Invalid(string packPath, string message)
        => new(packPath, message);

    private sealed record ArchivePath(string Key, string Path, bool IsDirectory);
    private sealed record OpenedPack(ZipArchive Archive, InspectionPlan Plan);
    private sealed record InspectionPlan(
        ModpackInspection Inspection, IReadOnlyList<OverridePlan> Overrides);
    private sealed record OverridePlan(
        ZipArchiveEntry Entry, string TargetPath, bool IsClient);
}
