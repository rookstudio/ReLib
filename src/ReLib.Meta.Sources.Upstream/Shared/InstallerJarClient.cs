using System.IO.Compression;
using System.Text.Json;
using ReLib.Meta.Sources.Upstream.Mojang.Json;

namespace ReLib.Meta.Sources.Upstream.Shared;

/// <summary>
/// Reads <c>version.json</c> (a Mojang-format version JSON) out of a Forge/NeoForge installer JAR
/// hosted on Maven.
/// </summary>
internal static class InstallerJarClient
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Entry names to look for, in priority order: modern installers ship
    /// <c>version.json</c>, legacy ones only <c>install_profile.json</c>.</summary>
    private static readonly string[] CandidateEntries = ["version.json", "install_profile.json"];

    /// <summary>
    /// Read the version JSON out of an installer JAR. Tries HTTP range requests first (tens of KB)
    /// and falls back to downloading the whole archive (several MB) when the server or the archive
    /// does not support that.
    /// </summary>
    /// <param name="http">HttpClient to use.</param>
    /// <param name="installerJarUrl">Full URL to the installer JAR.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The parsed version JSON, or null if extraction fails.</returns>
    public static async Task<PistonVersionJson?> GetVersionJsonFromJarAsync(
        HttpClient http,
        string installerJarUrl,
        CancellationToken ct = default)
    {
        // The wanted entry sits in the archive's tail, so a ranged read costs ~70 KB against a
        // ~6 MB installer. A null result means the ranged path is unusable (no range support, a
        // ZIP64/split archive, an HTML error page in place of the JAR) — not that the entry is
        // missing — so the full download below still runs and still throws on a dead URL.
        var ranged = await RangeZipReader.TryReadEntryAsync(http, installerJarUrl, CandidateEntries, ct)
            .ConfigureAwait(false);
        if (ranged != null)
        {
            return ranged.Name == null
                ? null
                : ParseVersionJson(System.Text.Encoding.UTF8.GetString(ranged.Content!), ranged.Name);
        }

        return await GetVersionJsonByFullDownloadAsync(http, installerJarUrl, ct).ConfigureAwait(false);
    }

    /// <summary>Download the whole installer JAR to a temp file and read the entry from it.</summary>
    private static async Task<PistonVersionJson?> GetVersionJsonByFullDownloadAsync(
        HttpClient http,
        string installerJarUrl,
        CancellationToken ct)
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            using (var response = await http.GetAsync(installerJarUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var fileStream = File.Create(tempFile);
                await using (fileStream.ConfigureAwait(false))
                {
                    await response.Content.CopyToAsync(fileStream, ct).ConfigureAwait(false);
                }
            }

            // A Maven CDN can serve an HTML error page with HTTP 200 — not a ZIP
            // (InvalidDataException) or valid JSON (JsonException). Both mean "no extractable
            // version.json": return null rather than leaking an exception that breaks the
            // IMetaSource error contract.
            try
            {
                using var archive = await ZipFile.OpenReadAsync(tempFile, ct).ConfigureAwait(false);

                var entry = CandidateEntries
                    .Select(archive.GetEntry)
                    .FirstOrDefault(static e => e != null);
                if (entry == null) return null;

                var entryStream = await entry.OpenAsync(ct).ConfigureAwait(false);
                await using (entryStream.ConfigureAwait(false))
                {
                    using var reader = new StreamReader(entryStream);
                    var json = await reader.ReadToEndAsync(ct).ConfigureAwait(false);

                    return ParseVersionJson(json, entry.Name);
                }
            }
            catch (InvalidDataException)
            {
                return null; // Downloaded body is not a valid ZIP
            }
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    /// <summary>
    /// Deserialize a version JSON, unwrapping the <c>versionInfo</c> envelope that legacy
    /// <c>install_profile.json</c> files nest the actual version JSON inside.
    /// </summary>
    private static PistonVersionJson? ParseVersionJson(string json, string entryName)
    {
        try
        {
            if (entryName == "install_profile.json")
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("versionInfo", out var versionInfo))
                {
                    return JsonSerializer.Deserialize<PistonVersionJson>(versionInfo.GetRawText(), JsonOptions);
                }
            }

            return JsonSerializer.Deserialize<PistonVersionJson>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null; // version.json is not valid JSON
        }
    }
}
