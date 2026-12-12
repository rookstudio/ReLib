using System.Text.Json;
using System.Text.Json.Serialization;
using System.IO.Compression;
using ReLib.Engine;

namespace ReLib.Engine.Installer;

using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Java;
using ReLib.Engine.Installer.Installers;
using ReLib.Engine.Installer.UpdateTasks;
using ReLib.Engine.Launch;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Libraries;

/// <summary>Converts a resolved LaunchProfile into a flat list of GameFileEntry items
/// ready for the IGameInstaller pipeline.</summary>
internal sealed class GameFileExtractor : IGameFileExtractor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Extract ALL downloadable files for a profile in one pass.</summary>
    /// <param name="profile">Resolved launch profile.</param>
    /// <param name="version">Minecraft version string.</param>
    /// <param name="paths">Filesystem path configuration.</param>
    /// <param name="javaInfo">Java runtime info. Null = skip Java extraction.</param>
    /// <param name="http">HttpClient for asset index download.</param>
    /// <param name="ct">Cancellation token.</param>
    public Task<List<GameFileEntry>> ExtractAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        JavaRuntimeInfo? javaInfo,
        HttpClient http,
        CancellationToken ct)
        => ExtractCoreAsync(profile, version, paths, javaInfo, http, ct);

    /// <summary>The extraction core. <paramref name="assetIndexCacheDir"/> redirects the asset
    /// index fetch/cache off the assets layout (a describe caller points it outside the install
    /// world), and <paramref name="materializeAssetLayout"/> gates pre-creating the layout objects
    /// directory. Both default to the install behaviour (cache under the assets dir, create it).</summary>
    private static async Task<List<GameFileEntry>> ExtractCoreAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        JavaRuntimeInfo? javaInfo,
        HttpClient http,
        CancellationToken ct,
        string? assetIndexCacheDir = null,
        bool materializeAssetLayout = true)
    {
        var files = new List<GameFileEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Libraries (launch classpath and module-path)
        foreach (var entry in ExtractLibraries(profile, paths))
        {
            if (seen.Add(entry.Path))
                files.Add(entry);
        }

        // Module-path libraries are consumed by ModLauncherTierStrategy and must be on disk too;
        // omitting them left a profile with a non-empty module path naming files nobody installed.
        foreach (var entry in ExtractLibrarySet(profile.ModuleLibraries, paths))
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
        foreach (var entry in await ExtractAssetsAsync(
            profile, paths, version, http, ct, assetIndexCacheDir, materializeAssetLayout)
            .ConfigureAwait(false))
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

    /// <summary>Describe the game-file install as a pure <see cref="InstallPlan"/> (relative paths,
    /// digests, native-extraction and legacy-asset actions), reusing the same enumeration and asset
    /// index read as <see cref="ExtractAsync"/>. Java runtime files are excluded.</summary>
    public async Task<InstallPlan> DescribeInstallAsync(
        LaunchProfile profile,
        string version,
        PathsConfig paths,
        HttpClient http,
        string? assetIndexCacheDir = null,
        CancellationToken ct = default)
    {
        var gameDir = Path.GetFullPath(PathUtils.ResolveGameDir(paths, version));

        // Reuse the download enumeration verbatim (no Java: the caller describes its own runtime).
        // ExtractAsync already collapses fallback-URL duplicates to one entry per target and reads
        // the asset index, so the plan is a faithful, relativised view of the same file set.
        // Describe writes nothing into the instance world: the asset index is fetched into
        // assetIndexCacheDir (a cache outside the world) and no layout directory is created, while
        // object paths stay anchored at the instance's assets layout.
        var entries = await ExtractCoreAsync(
            profile, version, paths, javaInfo: null, http, ct,
            assetIndexCacheDir: assetIndexCacheDir, materializeAssetLayout: false)
            .ConfigureAwait(false);

        var files = entries
            .Select(entry => new InstallFile
            {
                Name = entry.Name,
                RelativePath = Relative(gameDir, entry.Path),
                Url = entry.Url,
                FallbackUrls = entry.FallbackUrls,
                Digest = entry.Hash,
                DigestAlgorithm = entry.HashAlgorithm,
                Size = entry.Size == 0 ? null : entry.Size,
                IsAlwaysStale = entry.IsAlwaysStale,
                // Game files carry no post-tasks (only Java-runtime files get a chmod, and Java is
                // excluded here), so no Unix mode is ever set on this path.
                UnixMode = null,
            })
            .ToList();

        // ExtractAsync downloads the asset index inline (it must parse it to enumerate objects) and
        // never returns it as a file entry. A transcribing caller still has to materialise the index
        // in its own world, so surface it as an explicit file here.
        if (profile.AssetIndex is { Id: { } assetIndexId, Url: { } assetIndexUrl })
        {
            var assetsDir = Path.GetFullPath(paths.AssetsDirectory ?? Path.Combine(gameDir, "assets"));
            var indexRelative = Relative(gameDir, Path.Combine(assetsDir, "indexes", $"{assetIndexId}.json"));
            if (!files.Any(f => string.Equals(f.RelativePath, indexRelative, StringComparison.OrdinalIgnoreCase)))
            {
                files.Insert(0, new InstallFile
                {
                    Name = $"asset index '{assetIndexId}'",
                    RelativePath = indexRelative,
                    Url = assetIndexUrl,
                    Digest = profile.AssetIndex.Sha1,
                    DigestAlgorithm = FileHashAlgorithm.Sha1,
                    Size = profile.AssetIndex.Size == 0 ? null : profile.AssetIndex.Size,
                });
            }
        }

        var librariesDir = Path.GetFullPath(
            paths.LibrariesDirectory ?? Path.Combine(gameDir, "libraries"));
        var natives = DescribeNatives(
            profile,
            librariesDir,
            gameDir,
            new HashSet<string>(
                files.Select(file => file.RelativePath), StringComparer.OrdinalIgnoreCase));
        var legacyAssets = await DescribeLegacyAssetsAsync(
            profile, paths, gameDir, version, assetIndexCacheDir, ct).ConfigureAwait(false);

        var installer = InstallerProcessingPlanDescriber.Describe(
            profile, gameDir, librariesDir, version);

        return new InstallPlan
        {
            Files = files,
            Natives = natives,
            LegacyAssets = legacyAssets,
            Installer = installer,
        };
    }

    /// <inheritdoc />
    public IReadOnlyList<NativeLibrarySource> DescribeNatives(
        LaunchProfile profile, PathsConfig paths, string gameDirectory)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDirectory);
        var gameDir = gameDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var librariesDir = paths.LibrariesDirectory ?? Path.Combine(gameDir, "libraries");
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in ExtractLibraries(profile, paths))
            present.Add(Relative(gameDir, entry.Path));
        foreach (var entry in ExtractLibrarySet(profile.ModuleLibraries, paths))
            present.Add(Relative(gameDir, entry.Path));
        foreach (var entry in ExtractLibrarySet(profile.InstallerLibraries, paths))
            present.Add(Relative(gameDir, entry.Path));
        return DescribeNatives(profile, librariesDir, gameDir, present);
    }

    /// <summary>The native classifier jars to unpack, mirroring <see cref="ExtractNativesAsync"/>'s
    /// selection but described rather than executed. Only sources whose jar is actually a download
    /// entry are listed, so the extraction never names a file that will not be on disk.</summary>
    private static IReadOnlyList<NativeLibrarySource> DescribeNatives(
        LaunchProfile profile, string librariesDir, string gameDir, IReadOnlySet<string> present)
    {
        var natives = new List<NativeLibrarySource>();

        foreach (var library in profile.Libraries)
        {
            if (!TryNativeSource(
                library, librariesDir,
                out var nativePath, out var digest, out var algorithm, out var excludes))
                continue;

            var relative = Relative(gameDir, nativePath);
            if (!present.Contains(relative))
                continue; // No downloadable classifier jar — nothing to extract.

            natives.Add(new NativeLibrarySource
            {
                RelativePath = relative,
                Digest = digest,
                DigestAlgorithm = algorithm,
                ExtractExcludes = excludes,
            });
        }

        return natives;
    }

    /// <summary>The legacy-asset materialisation for a pre-1.8 layout, or null for the modern
    /// layout. Reads the (already-fetched) asset index to build the object copy list, exactly the
    /// input <see cref="MaterializeLegacyAssetsAsync"/> would act on.</summary>
    private static async Task<LegacyAssetMaterialization?> DescribeLegacyAssetsAsync(
        LaunchProfile profile, PathsConfig paths, string gameDir, string version,
        string? assetIndexCacheDir, CancellationToken ct)
    {
        var assetIndexId = profile.AssetIndex?.Id;
        if (string.IsNullOrEmpty(assetIndexId))
            return null;

        var assetsDir = Path.GetFullPath(paths.AssetsDirectory ?? Path.Combine(gameDir, "assets"));
        var layout = AssetLayoutResolver.Resolve(assetsDir, assetIndexId);
        if (layout == AssetLayout.Hashed)
            return null;

        var objects = new List<LegacyAssetObject>();
        // Read the index from the same place ExtractAssetsAsync fetched it: the describe path
        // redirects it to the cache dir outside the world, so reading it from assetsDir (as an
        // install would) finds nothing and yields an empty, wrong copy list.
        var indexesDir = Path.Combine(
            assetIndexCacheDir is null ? assetsDir : Path.GetFullPath(assetIndexCacheDir), "indexes");
        var indexPath = SafePath.ResolveWithinRoot(indexesDir, $"{assetIndexId}.json");
        if (File.Exists(indexPath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(indexPath, ct).ConfigureAwait(false);
                var index = JsonSerializer.Deserialize<AssetIndexJson>(json, JsonOptions);
                if (index?.Objects != null)
                {
                    foreach (var (key, value) in index.Objects)
                    {
                        if (string.IsNullOrEmpty(value?.Hash) || value.Hash.Length < 2)
                            continue;
                        objects.Add(new LegacyAssetObject
                        {
                            ObjectHash = value.Hash,
                            Name = key,
                            Size = value.Size,
                        });
                    }
                }
            }
            catch (JsonException)
            {
                // A corrupt index yields no copy list; the modern objects/ tree is still installed.
            }
        }

        var destination = AssetLayoutResolver.AssetsRootFor(layout, assetsDir, gameDir, assetIndexId);
        return new LegacyAssetMaterialization
        {
            Layout = layout,
            DestinationRelativePath = Relative(gameDir, destination),
            Objects = objects,
        };
    }

    /// <summary>A game-directory-relative, forward-slashed spelling of an absolute install path.</summary>
    private static string Relative(string gameDir, string absolutePath) =>
        Path.GetRelativePath(gameDir, absolutePath).Replace(Path.DirectorySeparatorChar, '/');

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
            // A local entry is already on disk and is placed on the classpath by its own path.
            // Describing it as a download would name a URL that does not exist.
            if (library.LocalPath is not null)
                continue;

            // Some legacy artifacts (LWJGL 2.x jinput-platform, lwjgl-platform) exist only
            // as classifier-specific native JARs — the main JAR artifact itself was never
            // published. Those entries carry a Natives spec but no download URL, and
            // ResolveUrl returns null for exactly that shape.
            var url = LibraryPathResolver.ResolveUrl(library);
            var localPath = LibraryPathResolver.ResolveLocalPath(library, librariesDir);

            // A null URL suppresses only the main artifact. The natives block below still has to
            // run: for a native-only entry the classifier JAR is the *whole* download, so
            // skipping the entry outright would leave 1.6–1.12.2 with no LWJGL natives at all
            // and the game dying on UnsatisfiedLinkError.
            if (url != null)
            {
                // Alternate repositories are alternatives for one target, not extra entries.
                // Emitting them as separate entries was silently defeated by the path
                // deduplication in ExtractCoreAsync, so a primary 404 never reached a mirror.
                var fallbackUrls = new List<string>();
                if (library.FallbackBaseUrls != null)
                {
                    foreach (var fallback in library.FallbackBaseUrls)
                    {
                        var fallbackUrl = $"{fallback.TrimEnd('/')}/{LibraryPathResolver.MavenToRelativePath(library.Name)}";
                        if (!string.Equals(fallbackUrl, url, StringComparison.Ordinal)
                            && !fallbackUrls.Contains(fallbackUrl, StringComparer.Ordinal))
                        {
                            fallbackUrls.Add(fallbackUrl);
                        }
                    }
                }

                yield return new GameFileEntry
                {
                    Name = library.Name,
                    Path = localPath,
                    Url = url,
                    FallbackUrls = fallbackUrls.AsReadOnly(),
                    Hash = library.Sha1 ?? library.Sha256,
                    HashAlgorithm = library.Sha1 != null
                        ? FileHashAlgorithm.Sha1
                        : FileHashAlgorithm.Sha256,
                    Size = library.Size ?? 0,
                    IsAlwaysStale = IsNonStandardExtension(library.Name),
                };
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
                        // No classifier metadata: rebuild the URL from the classifier coordinate
                        // against the entry's Maven base, defaulting to Mojang's repository, which
                        // hosts the legacy natives-* JARs. The main artifact's own Url is
                        // deliberately not reused — it points at a different file.
                        var nativeLib = new LibraryEntry
                        {
                            Name = nativeCoordinate,
                            MavenBaseUrl = library.MavenBaseUrl ?? MavenRepositories.LibrariesMinecraftNet,
                        };
                        nativeUrl = LibraryPathResolver.ResolveUrl(nativeLib);
                        // Hash stays null so the installer skips SHA-1 verification rather than
                        // applying the main artifact's hash, which would always fail — the native
                        // JAR is a different file.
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

                    // A native-only entry with neither classifier metadata nor a Maven base URL
                    // has nowhere to download from. Emitting Url = null! would hand the installer
                    // a NullReferenceException at request time; skip it instead.
                    if (nativeUrl != null)
                    {
                        yield return new GameFileEntry
                        {
                            Name = nativeName,
                            Path = nativePath,
                            Url = nativeUrl,
                            Hash = nativeHash,
                            Size = nativeSize ?? 0,
                        };
                    }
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
            Hash = profile.ClientJarSha1,
            Size = profile.ClientJarSize ?? 0,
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
            var localPath = SafePath.ResolveWithinRoot(Path.GetFullPath(runtimeDir), javaFile.Name);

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
    private static string BuildClassifierCoordinate(string mavenName, string classifier) =>
        MavenCoordinate.WithClassifier(mavenName, classifier);
    /// <summary>Download the asset index and produce GameFileEntry items for each asset object.</summary>
    internal static async Task<List<GameFileEntry>> ExtractAssetsAsync(
        LaunchProfile profile, PathsConfig paths, string version, HttpClient http, CancellationToken ct,
        string? indexCacheDir = null, bool createLayoutDirs = true)
    {
        var assetIndex = profile.AssetIndex;
        if (assetIndex?.Url == null || assetIndex.Id == null)
            return [];

        var assetsDir = Path.GetFullPath(paths.AssetsDirectory
            ?? Path.Combine(PathUtils.ResolveGameDir(paths, version), "assets"));

        // The object download entries always point at the game's assets layout, so their relative
        // paths stay instance-anchored. The index JSON, in contrast, is fetched and read from
        // indexCacheDir when one is given — a describe caller redirects it to a cache outside the
        // instance world so planning writes nothing there — and only the install path (createLayoutDirs)
        // pre-creates the layout objects directory it is about to fill.
        var objectsDir = Path.Combine(assetsDir, "objects");
        var indexesDir = Path.Combine(
            indexCacheDir is null ? assetsDir : Path.GetFullPath(indexCacheDir), "indexes");

        Directory.CreateDirectory(indexesDir);
        if (createLayoutDirs)
            Directory.CreateDirectory(objectsDir);

        // Ensure the asset index JSON is on disk before parsing the object list from it.
        // The index must be parsed to enumerate the individual asset objects, so it is
        // downloaded here (it is small, ~hundreds of KB) rather than queued through the
        // installer pipeline.
        var indexPath = SafePath.ResolveWithinRoot(indexesDir, $"{assetIndex.Id}.json");
        if (!await IsIndexCurrentAsync(indexPath, assetIndex.Sha1, ct).ConfigureAwait(false))
            await DownloadIndexAsync(indexPath, assetIndex.Url, assetIndex.Sha1, http, ct).ConfigureAwait(false);

        var entries = new List<GameFileEntry>();

        // Parse the (now present) index into per-object download entries (once).
        if (TryParseAssetIndex(indexPath, objectsDir, out var objects))
            entries.AddRange(objects);

        // Legacy layouts (virtual / map_to_resources) need the objects materialised under their
        // original names, but only after the downloads land — MaterializeLegacyAssetsAsync does
        // that, called from the install pipeline once this list has been fetched.
        return entries;
    }

    /// <summary>True when the asset index file exists on disk and, when a SHA-1 is known,
    /// its content matches it.</summary>
    private static async Task<bool> IsIndexCurrentAsync(string indexPath, string sha1, CancellationToken ct)
    {
        if (!File.Exists(indexPath))
            return false;

        if (string.IsNullOrEmpty(sha1))
            return false; // No hash to verify against — re-download rather than trust a stale file.

        using var stream = File.OpenRead(indexPath);
        var hash = await System.Security.Cryptography.SHA1.HashDataAsync(stream, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash) == sha1.ToLowerInvariant();
    }

    /// <summary>Download the asset index JSON to <paramref name="indexPath"/>, verifying the
    /// SHA-1 when one is provided. A failed or mismatched download throws.</summary>
    private static async Task DownloadIndexAsync(
        string indexPath, string url, string sha1, HttpClient http, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(indexPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // The index previously flowed through the retrying parallel installer pipeline;
        // fetched here once, add bounded retries so a single transient blip (DNS, reset,
        // 5xx, timeout) does not abort the entire install.
        const int maxAttempts = 3;
        Exception? last = null;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            // Each attempt gets its own scratch file; a shared suffix lets two installers
            // write the same index concurrently and hand a reader a truncated temp file.
            var tempPath = indexPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    using var file = File.Create(tempPath);
                    await stream.CopyToAsync(file, ct).ConfigureAwait(false);
                }

                if (!string.IsNullOrEmpty(sha1))
                {
                    using var verify = File.OpenRead(tempPath);
                    var hash = await System.Security.Cryptography.SHA1.HashDataAsync(verify, ct).ConfigureAwait(false);
                    if (Convert.ToHexStringLower(hash) != sha1.ToLowerInvariant())
                        throw new InvalidDataException($"SHA-1 mismatch for asset index {url}");
                }

                File.Move(tempPath, indexPath, overwrite: true);
                return;
            }
            catch (InvalidDataException)
            {
                // Deterministic content mismatch — retrying cannot fix it.
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
                throw;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Network timeout, not caller cancellation — retry.
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
                last = new IOException($"Timed out downloading asset index {url}");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { /* best effort */ }
                last = ex;
            }
        }

        throw last ?? new IOException($"Failed to download asset index {url}");
    }

    /// <summary>Materialise the asset objects for a legacy layout under their original names.
    ///
    /// <para>Pre-1.8 clients cannot read the hash-based <c>objects/</c> tree. A <c>legacy</c> index
    /// ("virtual") wants a flat copy at <c>assets/virtual/&lt;index-id&gt;/</c>; a <c>pre-1.6</c>
    /// index ("map_to_resources") wants it at <c>&lt;gameDir&gt;/resources/</c>. Both destinations
    /// come from <see cref="AssetLayoutResolver"/>, the same source the <c>--assetsDir</c>
    /// placeholder reads, so the copy always lands where the game will look.</para>
    ///
    /// <para>A no-op for the modern hash-based layout. Individual files that cannot be copied are
    /// skipped rather than failing the install — a partially materialised tree still boots.</para></summary>
    /// <param name="assetsDir">Absolute path to the assets root (the folder holding
    /// <c>indexes/</c> and <c>objects/</c>).</param>
    /// <param name="assetIndexId">Asset index id, e.g. <c>"legacy"</c>.</param>
    /// <param name="gameDir">Absolute path to the game directory, the parent of
    /// <c>resources/</c> for the <c>map_to_resources</c> layout.</param>
    /// <param name="ct">Cancellation token.</param>
    public static async Task MaterializeLegacyAssetsAsync(
        string assetsDir, string? assetIndexId, string gameDir, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(assetIndexId))
            return;

        var layout = AssetLayoutResolver.Resolve(assetsDir, assetIndexId);
        if (layout == AssetLayout.Hashed)
            return;

        var objectsDir = Path.Combine(assetsDir, "objects");
        if (!Directory.Exists(objectsDir))
            return;

        var indexPath = AssetLayoutResolver.IndexPath(assetsDir, assetIndexId);
        if (indexPath == null || !File.Exists(indexPath))
            return;

        AssetIndexJson? index;
        try
        {
            var json = await File.ReadAllTextAsync(indexPath, ct).ConfigureAwait(false);
            index = JsonSerializer.Deserialize<AssetIndexJson>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return;
        }

        if (index?.Objects == null)
            return;

        var destination = AssetLayoutResolver.AssetsRootFor(layout, assetsDir, gameDir, assetIndexId);
        Directory.CreateDirectory(destination);

        foreach (var (key, value) in index.Objects)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrEmpty(value?.Hash)
                || value.Hash.Length != 40
                || !value.Hash.All(Uri.IsHexDigit))
                continue;

            var objectPath = Path.Combine(objectsDir, value.Hash[..2], value.Hash);
            if (!File.Exists(objectPath))
                continue;

            string destinationPath;
            try
            {
                // Asset keys are remote data. A key containing `..` must never steer the
                // materialised copy outside the layout directory.
                destinationPath = SafePath.ResolveWithinRoot(destination, key);
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            if (File.Exists(destinationPath))
                continue;

            var destinationFileDir = Path.GetDirectoryName(destinationPath);
            if (destinationFileDir != null)
                Directory.CreateDirectory(destinationFileDir);

            try
            {
                File.Copy(objectPath, destinationPath, overwrite: false);
            }
            catch (IOException)
            {
                // Another process materialising the same shared tree — its copy is as good as ours.
            }
            catch (UnauthorizedAccessException)
            {
                // Permission issue — skip this file.
            }
        }
    }

    // Explicit interface implementation — delegates to the static method
    // so existing callers can keep using GameFileExtractor.MaterializeLegacyAssetsAsync(...).
    Task IGameFileExtractor.MaterializeLegacyAssetsAsync(
        string assetsDir, string? assetIndexId, string gameDir, CancellationToken ct)
        => MaterializeLegacyAssetsAsync(assetsDir, assetIndexId, gameDir, ct);

    /// <summary>Try to parse a cached asset index JSON file and produce asset entry objects.
    /// Returns false when the file is missing, corrupt, or empty.</summary>
    private static bool TryParseAssetIndex(string indexPath, string objectsDir, out List<GameFileEntry> entries)
    {
        entries = [];

        if (!File.Exists(indexPath))
            return false;

        try
        {
            var json = File.ReadAllText(indexPath);
            var index = JsonSerializer.Deserialize<AssetIndexJson>(json, JsonOptions);
            if (index?.Objects == null || index.Objects.Count == 0)
                return false;

            foreach (var (key, value) in index.Objects)
            {
                var hash = value.Hash;
                if (string.IsNullOrEmpty(hash)
                    || hash.Length != 40
                    || !hash.All(Uri.IsHexDigit))
                    continue;

                var prefix = hash[..2];
                var assetPath = Path.Combine(objectsDir, prefix, hash);
                var assetUrl = MinecraftAssetStore.ObjectUrl(hash);

                entries.Add(new GameFileEntry
                {
                    Name = $"asset/{key}",
                    Path = assetPath,
                    Url = assetUrl,
                    Hash = hash,
                    Size = value.Size,
                });
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ── Asset index JSON models ──────────────────────────────

    internal sealed record AssetIndexJson
    {
        public bool Virtual { get; init; }
        public Dictionary<string, AssetObjectJson>? Objects { get; init; }
    }

    internal sealed record AssetObjectJson
    {
        public string? Hash { get; init; }
        public long Size { get; init; }
    }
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

        var resolvedLibrariesDir = Path.GetFullPath(librariesDir);
        var resolvedNativesDir = Path.GetFullPath(nativesDir);

        foreach (var library in profile.Libraries)
        {
            if (!TryNativeSource(
                library, resolvedLibrariesDir,
                out var nativePath, out _, out _, out var excludes))
                continue;

            if (!File.Exists(nativePath))
                continue;

            try
            {
                await ExtractNativesFromJarAsync(nativePath, resolvedNativesDir, excludes, ct)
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
        using var stream = new FileStream(jarPath, FileMode.Open, FileAccess.Read, FileShare.Read);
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

            // Native JARs may contain nested paths, but only the file name belongs in the flat
            // extraction directory passed to java.library.path.
            var destPath = SafePath.ResolveWithinRoot(nativesDir, entry.Name);

            try
            {
                await entry.ExtractToFileAsync(destPath, overwrite: true, ct).ConfigureAwait(false);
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

    /// <summary>The native jar one library contributes on this platform, in either metadata shape:
    /// a legacy parent library with a per-OS <c>natives</c> map and classifier download, or a modern
    /// standalone library whose own coordinate already carries <c>:natives-&lt;platform&gt;</c> and
    /// no map at all. The two are deliberately resolved in one place so the install description and
    /// the extractor cannot disagree about which file is native.</summary>
    private static bool TryNativeSource(
        LibraryEntry library,
        string librariesDir,
        out string nativePath,
        out string? digest,
        out FileHashAlgorithm algorithm,
        out IReadOnlyList<string> excludes)
    {
        ArgumentNullException.ThrowIfNull(library);
        nativePath = string.Empty;
        digest = null;
        algorithm = FileHashAlgorithm.Sha1;
        excludes = library.ExtractExcludes;
        if (library.LocalPath is not null)
            return false;

        if (library.Natives is { Natives.Count: > 0 })
        {
            var classifier = ResolveNativeClassifier(library.Natives.Natives);
            if (classifier is null)
                return false;

            var coordinate = BuildClassifierCoordinate(library.Name, classifier);
            nativePath = LibraryPathResolver.ResolveLocalPath(
                new LibraryEntry { Name = coordinate }, librariesDir);
            if (library.Classifiers?.TryGetValue(classifier, out var artifact) == true)
                digest = artifact.Sha1;
            return true;
        }

        if (!NativeClassifierSelection.TryGetStandaloneClassifier(library.Name, out var classifierName)
            || !NativeClassifierSelection.IsPlatformClassifier(classifierName))
            return false;

        nativePath = LibraryPathResolver.ResolveLocalPath(library, librariesDir);
        if (!string.IsNullOrWhiteSpace(library.Sha1))
        {
            digest = library.Sha1;
            algorithm = FileHashAlgorithm.Sha1;
        }
        else if (!string.IsNullOrWhiteSpace(library.Sha256))
        {
            digest = library.Sha256;
            algorithm = FileHashAlgorithm.Sha256;
        }
        return true;
    }

    /// <summary>Resolve the platform-specific classifier name from a natives dictionary.
    /// The dictionary maps OS names to classifier suffixes
    /// (e.g. "linux" → "natives-linux", "windows" → "natives-windows").
    /// <para>The architecture-qualified name is tried first and the OS family second, because
    /// metadata uses both: LWJGL's ARM variants key their map on <c>"linux-arm64"</c> /
    /// <c>"osx-arm64"</c> alone, while everything published before the ARM ports keys on the bare
    /// family. Falling back to the family is what lets an Apple Silicon or ARM Linux machine use an
    /// x86_64 build under emulation instead of finding no classifier and silently shipping no
    /// natives.</para>
    /// Values may contain the placeholder <c>${arch}</c>, replaced with <c>"64"</c> or <c>"32"</c>
    /// based on the current process's bitness.</summary>
    internal static string? ResolveNativeClassifier(IReadOnlyDictionary<string, string>? natives)
        => ResolveNativeClassifier(natives, Platform.OsName);

    /// <param name="natives">OS name → classifier suffix map from the metadata.</param>
    /// <param name="osName">OS name to resolve for, in <see cref="Platform.OsName"/> form.</param>
    internal static string? ResolveNativeClassifier(
        IReadOnlyDictionary<string, string>? natives, string osName)
        => natives is null || natives.Count == 0
            ? null
            : new NativeLibrarySpec { Natives = natives }.ResolveClassifier(osName);
}
