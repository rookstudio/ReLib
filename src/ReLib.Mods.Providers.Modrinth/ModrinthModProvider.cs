using System.Text.Json;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;
using ReLib.Mods.Providers.Modrinth.Json;

namespace ReLib.Mods.Providers.Modrinth;

/// <summary>Mod provider for Modrinth (https://modrinth.com).
/// Supports search, version resolution, file download, and update checking.
/// Uses the Modrinth API v2.
/// All shared behavior (retry, caching, timeouts, version filtering) lives in
/// <see cref="ModProviderCore"/>; this adapter contributes only endpoints and JSON mapping.</summary>
public sealed class ModrinthModProvider : IModProvider, IDisposable
{
    /// <inheritdoc/>
    public ModSource Source => ModSource.Modrinth;

    private readonly HttpClient _http;
    private readonly ModProviderCore _core;
    private readonly bool _ownsClient;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Create a Modrinth provider with a pre-configured HttpClient.</summary>
    /// <param name="http">HttpClient. Provider endpoints are absolute, so the caller's BaseAddress
    /// is never modified; the caller retains ownership unless <paramref name="ownsClient"/> is true.</param>
    /// <param name="config">Optional configuration. Defaults are used when null.</param>
    /// <param name="ownsClient">If true, disposes the HttpClient on Dispose().</param>
    public ModrinthModProvider(HttpClient http, ReLibModsConfig? config = null, bool ownsClient = false)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _ownsClient = ownsClient;
        var cfg = config ?? new ReLibModsConfig();
        _core = new ModProviderCore(http, cfg, ModSource.Modrinth);
        // The Modrinth API mandates a uniquely-identifying User-Agent; apply the
        // configured value when the injected client does not already set one.
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(cfg.UserAgent);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ModSearchResult>> SearchAsync(
        string query, int limit = 20, int offset = 0, string? mcVersion = null, string? loader = null, CancellationToken ct = default)
    {
        // Clamp before the cache key is built so the key and the actual request agree.
        limit = Math.Clamp(limit, 1, 100);
        offset = Math.Max(offset, 0);
        return await _core.SearchCachedAsync(query, limit, offset, mcVersion, loader, async fetchCt =>
        {
            var url = ModrinthEndpoints.Search(query, limit, offset, mcVersion, loader);
            var body = await _core.GetJsonAsync<ModrinthSearchResponse>(url, JsonOptions, fetchCt)
                .ConfigureAwait(false);

            return body?.Hits?.Select(MapSearchResult).ToList().AsReadOnly() ?? [];
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ModVersionCandidate>> GetVersionsAsync(
        string projectId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(projectId))
            return [];

        var url = ModrinthEndpoints.ProjectVersions(projectId);
        List<ModrinthVersionResponse>? versions;
        try
        {
            versions = await _core.GetJsonAsync<List<ModrinthVersionResponse>>(url, JsonOptions, ct)
                .ConfigureAwait(false);
        }
        catch (ModProviderException ex) when (ex.HttpStatusCode == 404)
        {
            // Unknown project — no versions, not an error.
            return [];
        }

        if (versions == null || versions.Count == 0)
            return [];

        return versions
            .Select(MapCandidate)
            .Where(c => c != null)
            .Cast<ModVersionCandidate>()
            .ToList()
            .AsReadOnly();
    }

    /// <inheritdoc/>
    public async Task<Mod?> GetLatestVersionAsync(
        string projectId, string mcVersion, string? loader, CancellationToken ct = default)
    {
        var candidates = await GetVersionsAsync(projectId, ct).ConfigureAwait(false);
        var latest = ModProviderCore.SelectLatest(candidates, mcVersion, loader);
        return latest != null ? MapCandidateToMod(latest, projectId, mcVersion, loader) : null;
    }

    /// <inheritdoc/>
    public async Task<Mod?> GetFileAsync(
        string projectId, string fileId, CancellationToken ct = default)
    {
        var url = ModrinthEndpoints.Version(fileId);
        ModrinthVersionResponse? version;
        try
        {
            version = await _core.GetJsonAsync<ModrinthVersionResponse>(url, JsonOptions, ct)
                .ConfigureAwait(false);
        }
        catch (ModProviderException ex) when (ex.HttpStatusCode == 404)
        {
            // Unknown version — report as not found.
            return null;
        }

        var candidate = version != null ? MapCandidate(version) : null;
        return candidate != null ? MapCandidateToMod(candidate, projectId) : null;
    }

    /// <inheritdoc/>
    public Task<Stream> OpenDownloadStreamAsync(Mod mod, CancellationToken ct = default)
        => _core.OpenDownloadStreamAsync(mod, ct);

    /// <inheritdoc/>
    public async Task<bool?> CheckForUpdateAsync(Mod mod, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mod);

        if (!((IModProvider)this).CanHandle(mod) || string.IsNullOrEmpty(mod.ProjectId))
            return null;

        var url = ModrinthEndpoints.ProjectVersions(mod.ProjectId);
        List<ModrinthVersionResponse>? versions;
        try
        {
            versions = await _core.GetJsonAsync<List<ModrinthVersionResponse>>(url, JsonOptions, ct)
                .ConfigureAwait(false);
        }
        catch (ModProviderException ex) when (ex.HttpStatusCode == 404)
        {
            // Project removed upstream — unknown/infallible, not 'verified current'.
            return null;
        }

        if (versions == null || versions.Count == 0)
            return null;

        var candidates = versions
            .Select(MapCandidate)
            .Where(c => c != null)
            .Cast<ModVersionCandidate>()
            .ToList();

        var latest = ModProviderCore.SelectLatest(candidates, mod.McVersion, mod.Loader);
        return latest != null && latest.Id != mod.FileId;
    }

    /// <summary>Release resources if <c>ownsClient</c> was set.</summary>
    public void Dispose()
    {
        if (_ownsClient)
            _http.Dispose();
    }

    // ── Endpoints + JSON mapping only ──────────────────────────

    private static ModSearchResult MapSearchResult(ModrinthSearchHit hit)
    {
        // Note: Modrinth v2 search hits do not carry per-hit game-version/loader lists
        // (only version IDs in "versions"), so Versions stays empty here; the version
        // details are available via GetLatestVersionAsync/GetFileAsync.
        return new ModSearchResult
        {
            ProjectId = hit.Slug ?? hit.ProjectId,
            Name = hit.Title,
            Description = hit.Description,
            Author = hit.Author,
            Source = ModSource.Modrinth,
            IconUrl = hit.IconUrl,
            LatestVersion = hit.LatestVersion,
            // latest_version is the human-readable version number, not the opaque version id
            // accepted by GetFileAsync. The search hit carries only an unordered `versions` list.
            LatestVersionId = null,
            Downloads = hit.Downloads,
            Categories = hit.Categories ?? [],
        };
    }

    private static ModVersionCandidate? MapCandidate(ModrinthVersionResponse version)
    {
        var primary = version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault();
        if (primary == null)
            return null;

        return new ModVersionCandidate
        {
            Id = version.Id,
            DisplayName = version.Name,
            FileName = primary.Filename,
            VersionNumber = version.VersionNumber,
            DownloadUrl = primary.Url,
            Sha1 = primary.Hashes.Sha1,
            Sha512 = primary.Hashes.Sha512,
            GameVersions = version.GameVersions ?? [],
            Loaders = version.Loaders ?? [],
            PublishedAt = version.DatePublished,
        };
    }

    private static Mod? MapCandidateToMod(
        ModVersionCandidate candidate, string projectId, string? mcVersion = null, string? loader = null)
    {
        if (string.IsNullOrEmpty(candidate.DownloadUrl))
            return null;

        return new Mod
        {
            Id = $"{ModSource.Modrinth}:{projectId}",
            Name = candidate.DisplayName,
            FileName = candidate.FileName,
            Source = ModSource.Modrinth,
            Version = candidate.VersionNumber,
            ProjectId = projectId,
            FileId = candidate.Id,
            DownloadUrl = candidate.DownloadUrl,
            Sha1 = candidate.Sha1,
            Sha512 = candidate.Sha512,
            // Carry the resolution context so later update checks re-filter by the same
            // MC version/loader.
            McVersion = mcVersion ?? candidate.GameVersions?.FirstOrDefault(),
            Loader = loader ?? candidate.Loaders?.FirstOrDefault(),
        };
    }
}
