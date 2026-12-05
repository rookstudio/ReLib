using System.Globalization;
using System.Net.Http.Json;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Models;
using ReLib.Mods.Import.Formats;

namespace ReLib.Mods.Import.Importers;

/// <summary>Imports a CurseForge modpack (ZIP with <c>manifest.json</c>).
/// Format: ZIP containing <c>manifest.json</c> + optional <c>overrides/</c> directory.
/// Every mod file is resolved through the official CurseForge API and downloaded only from
/// the returned <c>downloadUrl</c>; an API key is therefore required. Files whose authors
/// disabled third-party distribution require a manual download.</summary>
public sealed class CurseForgeImporter : IModpackImporter
{
    private readonly PackExtractionCore _core;
    private readonly HttpClient _http;
    private readonly string? _apiKey;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly Regex LoaderIdPattern = new(
        @"^(?<loader>forge|fabric|neoforge|quilt)-(?<version>[\d.]+)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <inheritdoc/>
    public ImportPackFormat? Format => ImportPackFormat.CurseForge;

    /// <summary>Create a CurseForge importer.</summary>
    /// <param name="http">HttpClient for API requests and file downloads.</param>
    /// <param name="apiKey">CurseForge API key used to resolve official file metadata.
    /// A missing key produces <see cref="CurseForgeImportBlockedException"/> before downloading.</param>
    public CurseForgeImporter(HttpClient http, string? apiKey = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _core = new PackExtractionCore(_http);
        _apiKey = apiKey;
    }

    /// <inheritdoc/>
    public async Task<ImportResult?> TryImportAsync(
        string packPath, string instanceDir,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (!File.Exists(packPath))
            throw new ModpackImportException(packPath, "File not found.");

        CurseForgeManifest? manifest;
        using (var archive = await ZipFile.OpenReadAsync(packPath, ct).ConfigureAwait(false))
        {
            var entry = archive.GetEntry("manifest.json");
            if (entry == null) return null;

            try
            {
                var stream = await entry.OpenAsync(ct).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    manifest = await JsonSerializer.DeserializeAsync<CurseForgeManifest>(stream, JsonOptions, ct)
                        .ConfigureAwait(false);
                }
            }
            catch (JsonException ex)
            {
                throw new ModpackImportException(packPath, $"Invalid CurseForge manifest: {ex.Message}", ex);
            }
        }

        if (manifest == null || manifest.ManifestType != "minecraftModpack")
            return null;

        // Resolve loader from modLoaders
        string? loader = null;
        string? loaderVersion = null;

        if (manifest.Minecraft.ModLoaders is { Count: > 0 })
        {
            var primary = manifest.Minecraft.ModLoaders.FirstOrDefault(l => l.Primary)
                          ?? manifest.Minecraft.ModLoaders[0];

            var match = LoaderIdPattern.Match(primary.Id);
            if (match.Success)
            {
                loader = match.Groups["loader"].Value;
                loaderVersion = match.Groups["version"].Value;
            }
        }

        var mcVersion = manifest.Minecraft.Version;
        var instanceId = PackExtractionCore.Slugify(manifest.Name);
        // Extract directly into the caller-resolved instance (game) directory.
        // Creating a nested <slug>/ subdirectory here would hide mods/config from
        // the game — the caller already points us at the final game dir.
        var instancePath = instanceDir;
        Directory.CreateDirectory(instancePath);

        var modsDir = Path.Combine(instancePath, "mods");
        Directory.CreateDirectory(modsDir);

        var mods = new List<Mod>();
        var downloadedPaths = new List<string>();
        var totalFiles = manifest.Files.Count;
        var processed = 0;

        try
        {
            foreach (var file in manifest.Files)
            {
                ct.ThrowIfCancellationRequested();

                var download = await DownloadCurseForgeFileAsync(
                    packPath, file, modsDir, ct).ConfigureAwait(false);
                if (download.Mod != null)
                    mods.Add(download.Mod);
                if (download.Downloaded)
                    downloadedPaths.Add(download.Path);

                processed++;
                progress?.Report(totalFiles == 0 ? 100 : (double)processed / totalFiles * 100);
            }
        }
        catch
        {
            foreach (var path in downloadedPaths)
            {
                try { File.Delete(path); } catch { /* best effort */ }
            }

            throw;
        }

        // Extract overrides from ZIP (the returned paths are the OverrideFiles)
        var overrides = _core.ExtractOverrides(
            packPath, instancePath, ct: ct,
            overridesRoot: string.IsNullOrWhiteSpace(manifest.Overrides) ? "overrides" : manifest.Overrides);

        progress?.Report(100);

        return new ImportResult
        {
            InstanceId = instanceId,
            Name = manifest.Name,
            McVersion = mcVersion,
            Loader = loader,
            LoaderVersion = loaderVersion,
            Mods = mods.AsReadOnly(),
            OverrideFiles = overrides.AsReadOnly(),
        };
    }

    // ── Format knowledge ───────────────────────────────────────

    private async Task<(Mod? Mod, string Path, bool Downloaded)> DownloadCurseForgeFileAsync(
        string packPath, CurseForgeManifestFile file, string modsDir, CancellationToken ct)
    {
        if (_apiKey == null)
        {
            throw new CurseForgeImportBlockedException(
                packPath, file.ProjectId, file.FileId, CurseForgeImportBlockReason.ApiKeyRequired);
        }

        var metadata = await ResolveFileMetadataAsync(file.ProjectId, file.FileId, ct)
            .ConfigureAwait(false);
        if (metadata == null)
        {
            throw new ModpackImportException(
                packPath, $"CurseForge returned no metadata for project {file.ProjectId}, file {file.FileId}.");
        }

        if (string.IsNullOrWhiteSpace(metadata.DownloadUrl))
        {
            throw new CurseForgeImportBlockedException(
                packPath, file.ProjectId, file.FileId, CurseForgeImportBlockReason.NoDownloadUrl,
                metadata.FileName);
        }

        if (string.IsNullOrWhiteSpace(metadata.FileName))
        {
            throw new ModpackImportException(
                packPath, $"CurseForge returned no file name for project {file.ProjectId}, file {file.FileId}.");
        }

        var fileName = Path.GetFileName(metadata.FileName);
        if (!fileName.Equals(metadata.FileName, StringComparison.Ordinal))
        {
            throw new ModpackImportException(
                packPath, $"CurseForge returned an unsafe file name for project {file.ProjectId}, file {file.FileId}.");
        }

        var targetPath = Path.Combine(modsDir, fileName);
        var downloaded = !File.Exists(targetPath);
        if (downloaded)
            await _core.DownloadFileAsync(metadata.DownloadUrl, targetPath, ct).ConfigureAwait(false);

        return (CreateModRecord(fileName, file), targetPath, downloaded);
    }

    private async Task<CurseForgeFileData?> ResolveFileMetadataAsync(
        int projectId, int fileId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"https://api.curseforge.com/v1/mods/{projectId}/files/{fileId}");
        request.Headers.Add("X-Api-Key", _apiKey);

        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"CurseForge file metadata request failed with HTTP {(int)response.StatusCode}.",
                inner: null,
                response.StatusCode);
        }

        var body = await response.Content
            .ReadFromJsonAsync<CurseForgeFileResponseWrapper>(JsonOptions, ct)
            .ConfigureAwait(false);
        return body?.Data;
    }

    private static Mod CreateModRecord(string fileName, CurseForgeManifestFile file)
    {
        // Manifest ids are keys and URL fragments, never display text: they must not pick up
        // the current locale's digits.
        var projectId = file.ProjectId.ToString(CultureInfo.InvariantCulture);
        return new Mod
        {
            Id = $"{ModSource.CurseForge}:{projectId}",
            Name = fileName,
            FileName = fileName,
            Source = ModSource.CurseForge,
            ProjectId = projectId,
            FileId = file.FileId.ToString(CultureInfo.InvariantCulture),
        };
    }
}

internal sealed record CurseForgeFileResponseWrapper
{
    public CurseForgeFileData? Data { get; init; }
}

internal sealed record CurseForgeFileData
{
    public string? FileName { get; init; }
    public string? DownloadUrl { get; init; }
}
