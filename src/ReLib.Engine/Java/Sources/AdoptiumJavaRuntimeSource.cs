using System.Runtime.InteropServices;
using System.Text.Json;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Java.Models;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Engine.Java;
using ReLib.Engine.Abstractions.Java;

namespace ReLib.Engine.Java.Sources;

/// <summary>Downloads Java runtimes from Adoptium (Eclipse Temurin) using the v3 API.
/// Supports <c>.tar.gz</c> (Linux/macOS) and <c>.zip</c> (Windows) archives.</summary>
public sealed class AdoptiumJavaRuntimeSource : IJavaRuntimeSource
{
    private readonly HttpClient _http;
    private readonly AdoptiumJavaSourceOptions _options;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private const string AdoptiumApiBase = "https://api.adoptium.net/v3";

    /// <param name="http">HttpClient used for Adoptium API and download requests.</param>
    /// <param name="options">Source options (release type, OS/arch mapping overrides).</param>
    public AdoptiumJavaRuntimeSource(HttpClient http, AdoptiumJavaSourceOptions? options = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _options = options ?? new AdoptiumJavaSourceOptions();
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
        // 1. Query Adoptium API for the asset
        var apiUrl = $"{AdoptiumApiBase}/assets/latest/{majorVersion}/{_options.JvmImpl}" +
                     $"?architecture={arch}&image_type={_options.ImageType}&os={os}&vendor={_options.Vendor}";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_options.ApiTimeout);

        string json;
        try
        {
            json = await _http.GetStringAsync(apiUrl, cts.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            // 404 means this version doesn't exist for this platform
            return null;
        }

        var assets = JsonSerializer.Deserialize<List<AdoptiumAsset>>(json, JsonOptions);
        if (assets == null || assets.Count == 0)
            return null;

        var asset = assets[0];
        if (asset?.Binary?.Package?.Link == null)
            return null;

        var downloadUrl = asset.Binary.Package.Link;
        var packageName = asset.Binary.Package.Name ?? $"java-{majorVersion}.tar.gz";

        // 2. Create target directory for this installation
        var installDir = Path.Combine(paths.GetRuntimePath(), $"adoptium-java-{majorVersion}");
        Directory.CreateDirectory(installDir);

        // 3. Download archive
        var archivePath = Path.Combine(installDir, packageName);

        try
        {
            using (var httpStream = await _http.GetStreamAsync(downloadUrl, ct).ConfigureAwait(false))
            await using (var fileStream = new FileStream(archivePath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await httpStream.CopyToAsync(fileStream, ct).ConfigureAwait(false);
            }
        }
        catch
        {
            // Clean up failed download
            TryDelete(archivePath);
            return null;
        }

        // 4. Extract archive
        try
        {
            await ArchiveExtractor.ExtractAsync(archivePath, installDir, ct).ConfigureAwait(false);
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
