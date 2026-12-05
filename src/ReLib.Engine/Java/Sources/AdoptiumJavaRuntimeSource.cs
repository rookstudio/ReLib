using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Java.Models;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Engine.Java;
using ReLib.Engine.Abstractions.Java;

namespace ReLib.Engine.Java.Sources;

/// <summary>Downloads Java runtimes from Adoptium (Eclipse Temurin) using the v3 API.
/// Supports <c>.tar.gz</c> (Linux/macOS) and <c>.zip</c> (Windows) archives.</summary>
internal sealed class AdoptiumJavaRuntimeSource : IJavaRuntimeSource
{
    private readonly HttpClient _http;
    private readonly AdoptiumJavaSourceOptions _options;
    private readonly ILogger? _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private const string AdoptiumApiBase = "https://api.adoptium.net/v3";

    /// <param name="http">HttpClient used for Adoptium API and download requests.</param>
    /// <param name="options">Source options (release type, OS/arch mapping overrides).</param>
    /// <param name="logger">Optional logger. Worth wiring: it is how an unverifiable download
    /// (one Adoptium published no checksum for) becomes visible.</param>
    public AdoptiumJavaRuntimeSource(
        HttpClient http,
        AdoptiumJavaSourceOptions? options = null,
        ILogger<AdoptiumJavaRuntimeSource>? logger = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? new AdoptiumJavaSourceOptions();
        _logger = logger;
    }

    /// <summary>Describe an Adoptium archive without downloading or extracting it.</summary>
    public async Task<JavaRuntimePlan?> DescribeAsync(
        JavaRequirement requirement,
        CancellationToken ct = default)
    {
        var os = MapOs();
        var arch = MapArchitecture();
        foreach (var major in GetCandidateVersions(requirement))
        {
            var asset = await QueryAssetAsync(major, os, arch, ct).ConfigureAwait(false);
            var package = asset?.Binary?.Package;
            if (package?.Link == null)
                continue;
            if (string.IsNullOrWhiteSpace(package.Checksum))
                throw new InvalidDataException(
                    $"Adoptium runtime '{asset!.ReleaseName ?? major.ToString(CultureInfo.InvariantCulture)}' "
                    + "has no SHA-256 digest.");

            var packageName = package.Name ?? $"java-{major}.tar.gz";
            ValidatePackageName(packageName);
            var recipe = RecipeFor(packageName);
            var executable = OperatingSystem.IsWindows() ? "bin/java.exe" : "bin/java";
            var artifact = JavaRuntimePlanValidator.ValidateArtifact(new JavaRuntimeArtifact
            {
                Url = package.Link,
                DigestAlgorithm = JavaRuntimeDigestAlgorithm.Sha256,
                Digest = package.Checksum,
                Size = package.Size,
                RelativePath = packageName,
            });

            return JavaRuntimePlanValidator.Validate(new JavaRuntimePlan
            {
                Provider = "adoptium",
                RuntimeId = asset!.ReleaseName ?? $"temurin-{major}-{os}-{arch}",
                MajorVersion = major,
                Artifacts = [artifact],
                ExecutablePath = executable,
                ExecutableMode = 0x1ED,
                Recipe = recipe,
            });
        }

        return null;
    }

    /// <summary>Install an Adoptium Temurin runtime for the requirement; null when unavailable.</summary>
    public async Task<string?> TryInstallAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default)
    {
        var majorVersions = GetCandidateVersions(requirement);
        if (majorVersions.Count == 0)
            return null;

        var os = MapOs();
        var arch = MapArchitecture();

        foreach (var major in majorVersions)
        {
            try
            {
                var javaPath = await TryInstallVersionAsync(
                    major, os, arch, paths, ct).ConfigureAwait(false);
                if (javaPath != null)
                    return javaPath;
            }
            catch (OperationCanceledException) { throw; }
            catch (InvalidDataException)
            {
                // A checksum mismatch is not "this version is unavailable" — the bytes we were
                // served are not the bytes Adoptium published, and another major version will not
                // fix that. Swallowing it here would turn a tampered or corrupted download into a
                // bland "no runtime found", so it propagates: the caller logs the real reason and
                // falls back to a Java it already trusts.
                throw;
            }
            catch
            {
                // Failed for this version — try next
            }
        }

        return null;
    }

    private async Task<string?> TryInstallVersionAsync(
        int majorVersion, string os, string arch, PathsConfig paths, CancellationToken ct)
    {
        var asset = await QueryAssetAsync(majorVersion, os, arch, ct).ConfigureAwait(false);
        if (asset?.Binary?.Package?.Link == null)
            return null;

        var downloadUrl = asset.Binary.Package.Link;
        var packageName = asset.Binary.Package.Name ?? $"java-{majorVersion}.tar.gz";
        ValidatePackageName(packageName);

        // 2. Create target directory for this installation
        var installDir = Path.Combine(paths.GetRuntimePath(), $"adoptium-java-{majorVersion}");
        Directory.CreateDirectory(installDir);

        // 3. Download archive to a scratch path, verify it, and only then let it take the name
        //    the extractor reads. Writing straight to archivePath would leave a truncated file
        //    sitting there under a plausible name if the process died mid-copy; a file at
        //    archivePath has passed the checksum.
        var archivePath = Path.Combine(installDir, packageName);
        var partPath = archivePath + ".part";

        try
        {
            using (var httpStream = await _http.GetStreamAsync(downloadUrl, ct).ConfigureAwait(false))
            using (var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await httpStream.CopyToAsync(fileStream, ct).ConfigureAwait(false);
            }

            await VerifyPackageAsync(partPath, asset.Binary.Package.Checksum, packageName, ct)
                .ConfigureAwait(false);

            // The extractor picks tar.gz vs zip off the file name, so the verified bytes have to
            // land under the package's real name — hence rename rather than extract in place.
            File.Move(partPath, archivePath, overwrite: true);
        }
        catch (OperationCanceledException)
        {
            TryDelete(partPath);
            TryDelete(archivePath);
            TryDeleteDirectory(installDir);
            throw;
        }
        catch (InvalidDataException)
        {
            // Nothing that failed verification may survive as something a later run could pick up
            // and extract: this archive becomes an executable JVM.
            TryDelete(partPath);
            TryDelete(archivePath);
            TryDeleteDirectory(installDir);
            throw;
        }
        catch
        {
            // Clean up failed download
            TryDelete(partPath);
            TryDelete(archivePath);
            return null;
        }

        // 4. Extract archive
        try
        {
            await ArchiveExtractor.ExtractAsync(archivePath, installDir, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            TryDeleteDirectory(installDir);
            throw;
        }
        catch
        {
            // Extraction failed — clean up
            TryDeleteDirectory(installDir);
            return null;
        }
        finally
        {
            // Remove the archive after extraction
            TryDelete(archivePath);
        }

        // 5. Find the java binary
        return JavaBinaryFinder.FindInDirectory(installDir);
    }

    private async Task<AdoptiumAsset?> QueryAssetAsync(
        int majorVersion, string os, string arch, CancellationToken ct)
    {
        var apiUrl = $"{AdoptiumApiBase}/assets/latest/{majorVersion}/{_options.JvmImpl}" +
                     $"?architecture={arch}&image_type={_options.ImageType}&os={os}&vendor={_options.Vendor}";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_options.ApiTimeout);

        string json;
        try
        {
            json = await _http.GetStringAsync(apiUrl, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (HttpRequestException)
        {
            return null;
        }

        var assets = JsonSerializer.Deserialize<List<AdoptiumAsset>>(json, JsonOptions);
        return assets?.FirstOrDefault();
    }

    /// <summary>A package name comes from a provider response; it must be a single file name.
    /// Accepting a separator would let a compromised API write the archive outside the runtime
    /// directory before extraction even starts.</summary>
    private static void ValidatePackageName(string packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName)
            || packageName is "." or ".."
            || packageName.IndexOfAny(['/', '\\', '\0']) >= 0)
        {
            throw new InvalidDataException($"Unsafe Adoptium runtime package name: '{packageName}'.");
        }
    }

    private static JavaRuntimeTreeRecipe RecipeFor(string packageName)
    {
        var kind = packageName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            || packageName.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
            ? JavaRuntimeTreeRecipeKind.TarGzip
            : packageName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? JavaRuntimeTreeRecipeKind.Zip
                : throw new InvalidDataException(
                    $"Unsupported Adoptium runtime archive: '{packageName}'.");
        return new JavaRuntimeTreeRecipe
        {
            Kind = kind,
            StripLeadingPathComponents = 1,
        };
    }

    /// <summary>Check a downloaded package against the SHA-256 the Adoptium API published beside
    /// its download link.
    ///
    /// <para>Of everything the library downloads this archive is the one whose contents are handed
    /// straight to the OS as an executable, so an unverified byte here is arbitrary code under the
    /// player's account. The digest arrives in the same API response as the link, which makes
    /// skipping the check pure omission rather than a trade-off.</para>
    ///
    /// <para>An absent digest is not treated as a failure. <c>package.checksum</c> is not a
    /// guaranteed field of the v3 response — a non-Temurin vendor or a future API revision may omit
    /// it — and refusing to install then would break setups that work today for no security gain.
    /// The check is skipped only when the field is genuinely missing, never when it is present,
    /// and the skip is logged so it cannot pass unnoticed.</para></summary>
    private async Task VerifyPackageAsync(
        string path, string? expected, string packageName, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            _logger?.LogWarning(
                "Adoptium published no checksum for {PackageName}; extracting it unverified.",
                packageName);
            return;
        }

        string actual;
        using (var stream = File.OpenRead(path))
        {
            actual = Convert.ToHexString(
                await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false));
        }

        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"SHA-256 mismatch for Adoptium package \'{packageName}\': " +
                $"expected {expected}, got {actual.ToLowerInvariant()}.");
        }

        _logger?.LogDebug("Verified SHA-256 of Adoptium package {PackageName}.", packageName);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* best effort */ }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { /* best effort */ }
    }

    /// <summary>Determine which major versions to try, in priority order.
    /// Filters the requirement's MajorVersions against the source's supported set.
    /// If the requirement lists no versions, all supported versions are tried
    /// in descending order (newest first).</summary>
    private List<int> GetCandidateVersions(JavaRequirement requirement)
    {
        if (requirement.MajorVersions.Count > 0)
        {
            return requirement.MajorVersions
                .Where(v => _options.SupportedMajorVersions.Contains(v))
                .Distinct()
                .ToList();
        }

        // No requirement specified — try all supported, newest first
        return _options.SupportedMajorVersions.OrderByDescending(v => v).ToList();
    }

    /// <summary>Map Mojang/ReLib OS name to Adoptium OS name.</summary>
    private static string MapOs()
    {
        if (OperatingSystem.IsWindows()) return "windows";
        if (OperatingSystem.IsMacOS()) return "mac";
        return "linux"; // default for Linux and other Unix-like
    }

    /// <summary>Map .NET runtime architecture to Adoptium architecture name.</summary>
    private static string MapArchitecture()
    {
        var arch = RuntimeInformation.ProcessArchitecture;
        return arch switch
        {
            Architecture.X64 => "x64",
            Architecture.X86 => "x86",
            Architecture.Arm64 => "aarch64",
            Architecture.Arm => "arm",
            _ => "x64",
        };
    }
}
