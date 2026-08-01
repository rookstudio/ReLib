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

        if (fileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            await ExtractTarGzAsync(archivePath, targetDir, ct).ConfigureAwait(false);
        }
        else if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ExtractZip(archivePath, targetDir);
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

        await using var fileStream = new FileStream(archivePath, FileMode.Open, FileAccess.Read);
        await using var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress);

        await using var tarReader = new TarReader(gzipStream, leaveOpen: false);
        string? rootPrefix = null;

        TarEntry? entry;
        while ((entry = await tarReader.GetNextEntryAsync(cancellationToken: ct).ConfigureAwait(false)) != null)
        {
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

            var destPath = Path.GetFullPath(Path.Combine(targetDir, relativePath));

            // Ensure the path is within targetDir (prevent path traversal)
            if (!destPath.StartsWith(targetDir, StringComparison.Ordinal))
                throw new InvalidOperationException($"Path traversal detected: {entry.Name}");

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

    private static void ExtractZip(string archivePath, string targetDir)
    {
        // Zip archives from Adoptium have a root directory — skip it by extracting
        // each entry with the first segment removed.
        using var archive = ZipFile.OpenRead(archivePath);

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name))
                continue; // directory entry

            // Strip the root directory from the full name
            var parts = entry.FullName.Split('/');
            var relativePath = parts.Length > 1
                ? string.Join("/", parts.Skip(1))
                : entry.Name;

            if (string.IsNullOrEmpty(relativePath))
                continue;

            var destPath = Path.GetFullPath(Path.Combine(targetDir, relativePath));

            if (!destPath.StartsWith(targetDir, StringComparison.Ordinal))
                throw new InvalidOperationException($"Path traversal detected: {entry.FullName}");

            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            entry.ExtractToFile(destPath, overwrite: true);
        }
    }

    /// <summary>Extract the root directory prefix from a tar entry path.
    /// For <c>"jdk-17.0.19+10/bin/java"</c> returns <c>"jdk-17.0.19+10/"</c>.
    /// Returns null if the path has no directory component.</summary>
    private static string? ExtractRootPrefix(string entryName)
    {
        var slashIndex = entryName.IndexOf('/');
        return slashIndex >= 0 ? entryName[..(slashIndex + 1)] : null;
    }
}
