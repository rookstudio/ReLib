using System.Text.Json;
using System.Text.Json.Serialization;
using System.IO.Compression;

namespace ReLib.Engine.Installer;

using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Java;
using ReLib.Engine.Installer.UpdateTasks;
using ReLib.Engine.Launch;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Install;

/// <summary>Converts a resolved LaunchProfile into a flat list of GameFileEntry items
/// ready for the IGameInstaller pipeline.</summary>
public sealed partial class GameFileExtractor : IGameFileExtractor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Base URL for Minecraft asset downloads (hash-prefixed objects).</summary>
    internal const string AssetDownloadBaseUrl = "https://resources.download.minecraft.net/";

    /// <summary>Extract ALL downloadable files for a profile in one pass.</summary>
    /// <param name="profile">Resolved launch profile.</param>
    /// <param name="version">Minecraft version string.</param>
    /// <param name="paths">Filesystem path configuration.</param>
    /// <param name="javaInfo">Java runtime info. Null = skip Java extraction.</param>
    /// <param name="http">HttpClient for asset index download.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<List<GameFileEntry>> ExtractAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        JavaRuntimeInfo? javaInfo,
        HttpClient http,
        CancellationToken ct)
    {
        var files = new List<GameFileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Libraries (launch classpath)
        foreach (var entry in ExtractLibraries(profile, paths))
        {
            if (seen.Add(entry.Path))
                files.Add(entry);
        }

        // Installer libraries — download-only tooling a loader needs on disk (e.g. Forge's
        // installer JAR and processor toolchain). Not on the classpath, but ForgeWrapper reads
        // them from the libraries directory at launch, so they must be fetched here.
        foreach (var entry in ExtractLibrarySet(profile.InstallerLibraries, paths))
        {
            if (seen.Add(entry.Path))
                files.Add(entry);
        }

        // Assets
        foreach (var entry in await ExtractAssetsAsync(profile, paths, version, http, ct).ConfigureAwait(false))
        {
            if (seen.Add(entry.Path))
                files.Add(entry);
        }

        // Client jar
        var clientJar = ExtractClientJar(profile, version, paths);
        if (clientJar != null && seen.Add(clientJar.Path))
            files.Add(clientJar);

        // Java runtime
        if (javaInfo != null)
        {
            var manifestResolver = new JavaRuntimeManifestResolver(http);
            foreach (var entry in await ExtractJavaRuntimeAsync(manifestResolver, javaInfo, paths, ct).ConfigureAwait(false))
            {
                if (seen.Add(entry.Path))
                    files.Add(entry);
            }
        }

        return files;
    }

    // ── Library extraction ───────────────────────────────────

    /// <summary>Turn the profile's launch libraries into download entries.</summary>
    public static IEnumerable<GameFileEntry> ExtractLibraries(
        LaunchProfile profile, PathsConfig paths) =>
        ExtractLibrarySet(profile.Libraries, paths);

    /// <summary>Turn a library list into download entries under the libraries directory. Shared by
    /// the launch classpath libraries and the download-only installer libraries — both resolve to
    /// the same Maven-relative on-disk layout.</summary>
    public static IEnumerable<GameFileEntry> ExtractLibrarySet(
        IReadOnlyList<LibraryEntry> libraries, PathsConfig paths)
    {
        var librariesDir = paths.LibrariesDirectory;

        foreach (var library in libraries)
        {
            // Some legacy artifacts (LWJGL 2.x jinput-platform, lwjgl-platform) exist only
            // as classifier-specific native JARs — the main JAR artifact itself was never
            // published.  These entries have a Natives spec but no explicit download URL;
            // their resolver falls back to LibrariesMinecraftNet where the path 404s.
            // Skip the non-existent main artifact; native extraction below handles the
            // classifier JARs.
            var url = LibraryPathResolver.ResolveUrl(library);
            var localPath = LibraryPathResolver.ResolveLocalPath(library, librariesDir);

            // Skip libraries with no resolvable URL — native-only artifacts
            // (jinput-platform, lwjgl-platform) have no main JAR published.
            if (url == null) continue;

            yield return new GameFileEntry
            {
                Name = library.Name,
                Path = localPath,
                Url = url,
                Hash = library.Sha1 ?? library.Sha256,
                Size = library.Size ?? 0,
                IsAlwaysStale = IsNonStandardExtension(library.Name),
            };

            // Fallback URLs from metadata (alternate repos).  Emitted as separate entries;
            // the installer deduplicates by path — if the primary succeeds the fallback is
            // skipped; if the primary 404s the fallback is tried.
            if (library.FallbackBaseUrls != null)
            {
                foreach (var fallback in library.FallbackBaseUrls)
                {
                    var fallbackUrl = $"{fallback.TrimEnd('/')}/{LibraryPathResolver.MavenToRelativePath(library.Name)}";
                    if (fallbackUrl == url) continue;
                    yield return new GameFileEntry
                    {
                        Name = library.Name,
                        Path = localPath,
                        Url = fallbackUrl,
                        Hash = library.Sha1 ?? library.Sha256,
                        Size = library.Size ?? 0,
                        IsAlwaysStale = IsNonStandardExtension(library.Name),
                    };
                }
            }

            // Native library artifact (if applicable)
            if (library.Natives != null)
            {
                var classifier = ResolveNativeClassifier(library.Natives.Natives);
                if (classifier != null)
                {
                    var nativeName = $"{library.Name}:{classifier}";
                    var nativeCoordinate = BuildClassifierCoordinate(library.Name, classifier);

                    // Use classifier-specific artifact info from metadata when available.
                    // meta-launcher's downloads.classifiers carries per-classifier URLs and hashes;
                    // falling back to Maven coordinate reconstruction for Type B/C libraries.
                    string? nativeUrl;
                    string? nativeHash;
                    long? nativeSize;
                    if (library.Classifiers?.TryGetValue(classifier, out var classifierArtifact) == true)
                    {
                        nativeUrl = classifierArtifact.Url;
                        nativeHash = classifierArtifact.Sha1;
                        nativeSize = classifierArtifact.Size;
                    }
                    else
                    {
                        var nativeLib = new LibraryEntry
                        {
                            Name = nativeName,
                            MavenBaseUrl = library.MavenBaseUrl,
                            Url = library.Url,
                        };
                        nativeUrl = LibraryPathResolver.ResolveUrl(nativeLib);
                        // Fallback: no classifier-specific metadata available.
                        // Set hash to null so the installer skips SHA-1 verification
                        // rather than using the main artifact's hash (which would
                        // always fail since the native JAR is a different file).
                        nativeHash = null;
                        nativeSize = null;
                    }

                    var nativePath = LibraryPathResolver.ResolveLocalPath(
                        new LibraryEntry
                        {
                            Name = nativeCoordinate,
                            MavenBaseUrl = library.MavenBaseUrl,
                            Url = nativeUrl,
                        },
                        librariesDir);

                    yield return new GameFileEntry
                    {
                        Name = nativeName,
                        Path = nativePath,
                        Url = nativeUrl!,
                        Hash = nativeHash,
                        Size = nativeSize ?? 0,
                    };
                }
            }
        }
    }

    // ── Client jar extraction ────────────────────────────────

    /// <summary>Create a download entry for the main client JAR; null when no URL is known.</summary>
    public static GameFileEntry? ExtractClientJar(
        LaunchProfile profile, string version, PathsConfig paths)
    {
        var url = profile.ClientJarUrl;
        if (string.IsNullOrEmpty(url))
            return null;

        var localPath = paths.ClientJarPath ?? paths.GetVersionJarPath(version);

        return new GameFileEntry
        {
            Name = $"{version}.jar",
            Path = localPath,
            Url = url,
            Hash = null, // no hash available for client jar
        };
    }

    // ── Java runtime extraction ──────────────────────────────

    /// <summary>Resolve the Java runtime file manifest into download entries.</summary>
    public static async Task<IEnumerable<GameFileEntry>> ExtractJavaRuntimeAsync(
        IJavaRuntimeManifestResolver resolver, JavaRuntimeInfo javaInfo, PathsConfig paths, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(javaInfo.ManifestUrl))
            return [];

        var files = await resolver.GetFilesAsync(javaInfo.ManifestUrl, ct).ConfigureAwait(false);
        if (files.Count == 0)
            return [];

        var runtimeDir = paths.GetRuntimePath();
        var entries = new List<GameFileEntry>(files.Count);

        foreach (var javaFile in files)
        {
            var localPath = Path.Combine(runtimeDir, javaFile.Name);

            var entry = new GameFileEntry
            {
                Name = javaFile.Name,
                Path = localPath,
                Url = javaFile.Url,
                Hash = javaFile.Sha1,
                Size = javaFile.Size,
            };

            if (javaFile.Executable)
            {
                entry = entry with
                {
                    PostTasks = [new ChmodTask(0x1ED)], // 755
                };
            }

            entries.Add(entry);
        }

        return entries;
    }

    // ── Helpers ──────────────────────────────────────────────

    /// <summary>Check whether a Maven coordinate carries a non-standard extension marker.
    /// Artifacts with non-<c>.jar</c> extensions (e.g. <c>@zip</c>) set by
    /// the <c>NormalizeExtension</c> method in the meta-launcher mapper are always considered stale,
    /// since they represent generated artifacts (mcp_config, neoform) that must be re-downloaded
    /// on every install to ensure the correct version is on disk.</summary>
    private static bool IsNonStandardExtension(string mavenName)
        => mavenName.AsSpan().IndexOf('@') >= 0;

    /// <summary>Build a classifier-qualified Maven coordinate from a base coordinate and classifier.
    /// Given <c>"group:artifact:version"</c> and <c>"natives-linux"</c>, returns
    /// <c>"group:artifact:version:natives-linux"</c>.</summary>
    private static string BuildClassifierCoordinate(string mavenName, string classifier)
    {
        var parts = mavenName.Split(':');
        return parts.Length >= 3
            ? $"{parts[0]}:{parts[1]}:{parts[2]}:{classifier}"
            : $"{mavenName}:{classifier}";
    }
}
