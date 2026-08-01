using System.IO.Compression;

namespace ReLib.Engine.Installer;

using ReLib.Engine.Launch;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Meta.Abstractions;


/// <summary>Native library extraction: extracts .so/.dll/.dylib files from classifier JARs
/// (LWJGL 2-era libraries) to the natives directory for platform-specific loading.</summary>
public sealed partial class GameFileExtractor
{
    /// <summary>Extract native .so/.dll/.dylib files from classifier JARs to the natives directory.
    /// Required for LWJGL 2-era profiles; LWJGL 3 handles this at runtime.</summary>
    /// <param name="profile">Resolved launch profile containing native library entries.</param>
    /// <param name="librariesDir">Absolute path to the libraries directory.</param>
    /// <param name="nativesDir">Absolute path to the natives extraction directory.</param>
    /// <param name="ct">Cancellation token.</param>
    public static async Task ExtractNativesAsync(
        LaunchProfile profile, string librariesDir, string nativesDir, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        foreach (var library in profile.Libraries)
        {
            if (library.Natives == null || library.Natives.Natives.Count == 0)
                continue;

            var classifier = ResolveNativeClassifier(library.Natives.Natives);
            if (classifier == null)
                continue;

            var nativeName = BuildClassifierCoordinate(library.Name, classifier);
            var nativePath = LibraryPathResolver.ResolveLocalPath(
                new LibraryEntry { Name = nativeName }, librariesDir);

            if (!File.Exists(nativePath))
                continue;

            try
            {
                await ExtractNativesFromJarAsync(nativePath, nativesDir, library.ExtractExcludes, ct)
                    .ConfigureAwait(false);
            }
            catch (InvalidDataException)
            {
                // Corrupt JAR — skip this native library
            }
            catch (IOException)
            {
                // I/O error reading JAR — skip this native library
            }
        }
    }

    /// <summary>Extract native files from a JAR to the natives directory, excluding any files
    /// listed in <paramref name="extractExcludes"/>.</summary>
    private static async Task ExtractNativesFromJarAsync(
        string jarPath, string nativesDir, IReadOnlyList<string> extractExcludes, CancellationToken ct)
    {
        await using var stream = new FileStream(jarPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

        // Build set of excluded paths for O(1) lookup.
        var excludes = extractExcludes.Count > 0
            ? new HashSet<string>(extractExcludes, StringComparer.OrdinalIgnoreCase)
            : null;

        Directory.CreateDirectory(nativesDir);

        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();

            // Only extract native library files (.so, .dll, .dylib)
            var ext = Path.GetExtension(entry.Name);
            if (ext is not (".so" or ".dll" or ".dylib"))
                continue;

            // Check extract excludes
            if (excludes?.Contains(entry.FullName) == true)
                continue;

            var destPath = Path.GetFullPath(Path.Combine(nativesDir, entry.Name));

            // Prevent path traversal
            if (!destPath.StartsWith(nativesDir, StringComparison.Ordinal))
                continue;

            try
            {
                entry.ExtractToFile(destPath, overwrite: true);
            }
            catch (IOException)
            {
                // File already exists and is in use — skip
            }

            // Make extracted files executable on Unix
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    File.SetUnixFileMode(destPath,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                        UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                        UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
                catch
                {
                    // Platform may not support UnixFileMode — skip
                }
            }
        }
    }

    /// <summary>Resolve the platform-specific classifier name from a natives dictionary.
    /// The dictionary maps OS names to classifier suffixes
    /// (e.g. "linux" → "natives-linux", "windows" → "natives-windows").
    /// Values may contain the placeholder <c>${arch}</c>, replaced with <c>"64"</c> or <c>"32"</c>
    /// based on the current process's bitness.</summary>
    internal static string? ResolveNativeClassifier(IReadOnlyDictionary<string, string>? natives)
    {
        if (natives == null || natives.Count == 0)
            return null;

        string? classifier = null;

        if (OperatingSystem.IsWindows())
            natives.TryGetValue("windows", out classifier);
        else if (OperatingSystem.IsMacOS())
        {
            // Prefer the precise classifier on Apple Silicon ("osx-arm64");
            // Intel "osx" remains the fallback on ARM machines too.
            if (!natives.TryGetValue(Platform.OsName, out classifier) && Platform.IsArmMac)
                natives.TryGetValue("osx", out classifier);
        }
        else if (OperatingSystem.IsLinux())
            natives.TryGetValue("linux", out classifier);

        if (classifier == null)
            return null;

        // Replace ${arch} placeholder with actual bitness (e.g. "natives-windows-${arch}" → "natives-windows-64")
        var arch = Environment.Is64BitOperatingSystem ? "64" : "32";
        return classifier.Replace("${arch}", arch);
    }
}
