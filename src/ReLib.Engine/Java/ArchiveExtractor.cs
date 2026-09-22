using System.IO.Compression;

namespace ReLib.Engine.Java;

#if NET7_0_OR_GREATER
using System.Formats.Tar;
#endif

/// <summary>Extracts Java runtime archives (.tar.gz on Linux/Mac, .zip on Windows)
/// to a target directory, stripping the root directory from archive paths.</summary>
internal static class ArchiveExtractor
{
    /// <summary>Extract an archive file to <paramref name="targetDir"/>.
    /// Supports <c>.tar.gz</c> and <c>.zip</c> formats.
    /// Strips the root directory component from archive entries so that
    /// <c>jdk-17.0.19+10/bin/java</c> becomes <c>{targetDir}/bin/java</c>.</summary>
    public static async Task ExtractAsync(string archivePath, string targetDir, CancellationToken ct)
    {
        var extension = Path.GetExtension(archivePath);
        var fileName = Path.GetFileName(archivePath);
        var resolvedTargetDir = Path.GetFullPath(targetDir);

        if (fileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            await ExtractTarGzAsync(archivePath, resolvedTargetDir, ct).ConfigureAwait(false);
        }
        else if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            await ExtractZipAsync(archivePath, resolvedTargetDir, ct).ConfigureAwait(false);
        }
        else
        {
            throw new InvalidOperationException(
                $"Unsupported archive format: {archivePath}");
        }
    }

    private static async Task ExtractTarGzAsync(string archivePath, string targetDir, CancellationToken ct)
    {
#if NET7_0_OR_GREATER
        Directory.CreateDirectory(targetDir);

        // Synchronous streams all the way down, so an async disposal would only wrap a
        // synchronous one: `using` is what actually happens.
        using var fileStream = new FileStream(archivePath, FileMode.Open, FileAccess.Read);
        using var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress);

        using var tarReader = new TarReader(gzipStream, leaveOpen: false);
        string? rootPrefix = null;

        TarEntry? entry;
        while ((entry = await tarReader.GetNextEntryAsync(cancellationToken: ct).ConfigureAwait(false)) != null)
        {
            ValidateArchiveEntryPath(targetDir, entry.Name);

            // Determine the root directory prefix from the first entry
            rootPrefix ??= ExtractRootPrefix(entry.Name);

            // Strip the root prefix from the entry name
            var relativePath = entry.Name;
            if (rootPrefix != null && relativePath.StartsWith(rootPrefix, StringComparison.Ordinal))
            {
                relativePath = relativePath[rootPrefix.Length..];
            }

            if (string.IsNullOrEmpty(relativePath))
                continue;

            string destPath;
            try
            {
                destPath = SafePath.ResolveWithinRoot(targetDir, relativePath);
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidDataException($"Unsafe archive entry path: {entry.Name}", ex);
            }

            if (entry.EntryType == TarEntryType.Directory)
            {
                Directory.CreateDirectory(destPath);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                await entry.ExtractToFileAsync(destPath, overwrite: true, cancellationToken: ct)
                    .ConfigureAwait(false);

                // Preserve executable permission from the tar entry
                if (!OperatingSystem.IsWindows())
                {
#pragma warning disable CA1416 // Validate platform compatibility
                    var mode = (int)entry.Mode;
                    File.SetUnixFileMode(destPath, (UnixFileMode)(mode & 0x1FF));
#pragma warning restore CA1416
                }
            }
        }
#else
        throw new PlatformNotSupportedException("Tar extraction requires .NET 7 or later.");
#endif
    }

    private static async Task ExtractZipAsync(
        string archivePath, string targetDir, CancellationToken ct)
    {
        // Zip archives from Adoptium have a root directory — skip it by extracting
        // each entry with the first segment removed.
        using var archive = await ZipFile.OpenReadAsync(archivePath, ct).ConfigureAwait(false);

        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            ValidateArchiveEntryPath(targetDir, entry.FullName);

            if (string.IsNullOrEmpty(entry.Name))
                continue; // directory entry

            // Strip the root directory from the full name
            var parts = entry.FullName.Split('/');
            var relativePath = parts.Length > 1
                ? string.Join("/", parts.Skip(1))
                : entry.Name;

            if (string.IsNullOrEmpty(relativePath))
                continue;

            string destPath;
            try
            {
                destPath = SafePath.ResolveWithinRoot(targetDir, relativePath);
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidDataException($"Unsafe archive entry path: {entry.FullName}", ex);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            await entry.ExtractToFileAsync(destPath, overwrite: true, ct).ConfigureAwait(false);
        }
    }

    private static void ValidateArchiveEntryPath(string targetDir, string entryPath)
    {
        try
        {
            _ = SafePath.ResolveWithinRoot(targetDir, entryPath);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidDataException($"Unsafe archive entry path: {entryPath}", ex);
        }
    }

    /// <summary>Extract the root directory prefix from a tar entry path.
    /// For <c>"jdk-17.0.19+10/bin/java"</c> returns <c>"jdk-17.0.19+10/"</c>.
    /// Returns null if the path has no directory component.</summary>
    private static string? ExtractRootPrefix(string entryName)
    {
        var slashIndex = entryName.IndexOf('/', StringComparison.Ordinal);
        return slashIndex >= 0 ? entryName[..(slashIndex + 1)] : null;
    }
}
