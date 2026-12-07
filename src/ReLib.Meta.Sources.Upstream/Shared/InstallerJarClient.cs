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

    /// <summary>Both metadata documents an installer can publish. <c>version.json</c> is the
    /// launch profile; <c>install_profile.json</c> carries the processor description and the
    /// data artifacts those processors consume or produce.</summary>
    internal sealed record Contents(
        PistonVersionJson? Version,
        Loader.InstallProfileJson? InstallProfile,
        string? VersionEntryName);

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
        => (await GetContentsAsync(http, installerJarUrl, ct).ConfigureAwait(false))?.Version;

    /// <summary>
    /// Read both <c>version.json</c> and <c>install_profile.json</c> from the installer. The
    /// ranged path is tried first for each document; any condition that makes ranges unusable
    /// falls back to one full download that reads both entries from the same archive.
    /// </summary>
    public static async Task<Contents?> GetContentsAsync(
        HttpClient http,
        string installerJarUrl,
        CancellationToken ct = default)
    {
        var version = await RangeZipReader.TryReadEntryAsync(
                http, installerJarUrl, CandidateEntries, ct)
            .ConfigureAwait(false);

        if (version != null && version.Name == null)
            return new Contents(null, null, null); // archive has neither entry

        if (version != null)
        {
            var versionEntryName = version.Name!;
            var installProfile = versionEntryName == "install_profile.json"
                ? ParseProfileEntry(version.Content!, versionEntryName)
                : await TryReadProfileEntryAsync(http, installerJarUrl, ct).ConfigureAwait(false);

            // A ranged version read plus a failed ranged profile read is the one combination that
            // cannot be completed without the whole archive: fall through to the full download.
            if (installProfile != null || versionEntryName == "install_profile.json")
            {
                return new Contents(
                    ParseVersionJson(
                        System.Text.Encoding.UTF8.GetString(version.Content!), versionEntryName),
                    installProfile,
                    versionEntryName);
            }
        }

        return await GetContentsByFullDownloadAsync(http, installerJarUrl, ct).ConfigureAwait(false);
    }

    private static async Task<Loader.InstallProfileJson?> TryReadProfileEntryAsync(
        HttpClient http, string installerJarUrl, CancellationToken ct)
    {
        var profile = await RangeZipReader.TryReadEntryAsync(
                http, installerJarUrl, ["install_profile.json"], ct)
            .ConfigureAwait(false);
        if (profile is not { Name: not null })
            return null;

        return ParseProfileEntry(profile.Content!, profile.Name);
    }

    private static Loader.InstallProfileJson? ParseProfileEntry(byte[] content, string entryName)
    {
        _ = entryName;
        var json = System.Text.Encoding.UTF8.GetString(content);
        return JsonSerializer.Deserialize<Loader.InstallProfileJson>(json, JsonOptions);
    }

    /// <summary>Download the whole installer JAR to a temp file and read both entries.</summary>
    private static async Task<Contents?> GetContentsByFullDownloadAsync(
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

            try
            {
                using var archive = await ZipFile.OpenReadAsync(tempFile, ct).ConfigureAwait(false);

                string? versionJson = null;
                string? versionEntry = null;
                string? installProfileJson = null;

                var versionEntryInfo = CandidateEntries
                    .Select(archive.GetEntry)
                    .FirstOrDefault(static e => e != null);
                if (versionEntryInfo != null)
                {
                    versionEntry = versionEntryInfo.Name;
                    versionJson = await ReadEntryTextAsync(versionEntryInfo, ct).ConfigureAwait(false);
                }

                var profileEntry = archive.GetEntry("install_profile.json");
                if (profileEntry != null)
                    installProfileJson = await ReadEntryTextAsync(profileEntry, ct).ConfigureAwait(false);

                if (versionJson == null && installProfileJson == null)
                    return null;

                var version = versionJson != null
                    ? ParseVersionJson(versionJson, versionEntry ?? "version.json")
                    : installProfileJson != null
                        ? ParseVersionJson(installProfileJson, "install_profile.json")
                        : null;

                var installProfile = installProfileJson != null
                    ? JsonSerializer.Deserialize<Loader.InstallProfileJson>(installProfileJson, JsonOptions)
                    : null;

                return new Contents(version, installProfile, versionEntry);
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

    private static async Task<string> ReadEntryTextAsync(ZipArchiveEntry entry, CancellationToken ct)
    {
        // Installer metadata is small; refuse a pathological entry rather than buffering it.
        if (entry.Length > 16 * 1024 * 1024)
            throw new InvalidDataException($"Installer entry '{entry.FullName}' is too large.");

        var stream = await entry.OpenAsync(ct).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Deserialize a version JSON, unwrapping the <c>versionInfo</c> envelope that legacy
    /// <c>install_profile.json</c> files nest the actual version JSON inside.
    /// </summary>
    private static PistonVersionJson? ParseVersionJson(string json, string entryName)
    {
        // A malformed document must be a typed source failure, not "this loader has no versions":
        // returning null here made an unparsable Forge/NeoForge installer look like a missing
        // component and hid the real cause from the launcher.
        if (entryName == "install_profile.json")
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("versionInfo", out var versionInfo))
                return JsonSerializer.Deserialize<PistonVersionJson>(versionInfo.GetRawText(), JsonOptions);
        }

        return JsonSerializer.Deserialize<PistonVersionJson>(json, JsonOptions);
    }
}
