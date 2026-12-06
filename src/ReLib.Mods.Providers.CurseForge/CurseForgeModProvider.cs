using System.Globalization;
using System.Text.Json;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Abstractions.Providers;
using ReLib.Mods.Providers.CurseForge.Json;

namespace ReLib.Mods.Providers.CurseForge;

/// <summary>Mod provider for CurseForge (https://www.curseforge.com/minecraft/mc-mods).
/// Requires an API key obtained from https://docs.curseforge.com/.
/// Pass the key as the <c>X-Api-Key</c> header on the supplied HttpClient,
/// or use the <see cref="CurseForgeModProvider(string, ReLibModsConfig?)"/> constructor for auto-setup.
/// All shared behavior (retry, caching, timeouts, version filtering) lives in
/// <see cref="ModProviderCore"/>; this adapter contributes only endpoints and JSON mapping.</summary>
public sealed class CurseForgeModProvider : IModProvider, IDisposable
{
    /// <inheritdoc/>
    public ModSource Source => ModSource.CurseForge;

    private readonly HttpClient _http;
    private readonly ModProviderCore _core;
    private readonly bool _ownsClient;
    private readonly string? _apiKey;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Create a CurseForge provider with a pre-configured HttpClient.</summary>
    /// <param name="http">HttpClient. Provider endpoints are absolute, so the caller's BaseAddress
    /// is never modified; the caller retains ownership unless <paramref name="ownsClient"/> is true.
    /// Supply <paramref name="apiKey"/> to add <c>X-Api-Key</c> per request instead of mutating a
    /// shared client's default headers; a key pre-set on the client remains supported.</param>
    /// <param name="config">Optional configuration.</param>
    /// <param name="ownsClient">If true, disposes the HttpClient on Dispose().</param>
    /// <param name="apiKey">Optional API key applied to API requests only, never to downloads.</param>
    public CurseForgeModProvider(
        HttpClient http,
        ReLibModsConfig? config = null,
        bool ownsClient = false,
        string? apiKey = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _ownsClient = ownsClient;
        _apiKey = apiKey;
        var cfg = config ?? new ReLibModsConfig();
        _core = new ModProviderCore(http, cfg, ModSource.CurseForge, ApplyApiKey);
        // The core adds the configured User-Agent per request when the caller's client does
        // not already set one. Do not mutate the shared client here.
    }

    /// <summary>Create a CurseForge provider with automatic HttpClient setup.</summary>
    /// <param name="apiKey">CurseForge API key. See https://docs.curseforge.com/.</param>
    /// <param name="config">Optional configuration.</param>
    public CurseForgeModProvider(string apiKey, ReLibModsConfig? config = null)
        : this(CreateHttpClient(apiKey), config, ownsClient: true, apiKey: apiKey)
    {
    }

    /// <summary>Create a CurseForge provider over a caller-owned HttpClient, adding the API key
    /// per API request so a shared transport never carries it to another host.</summary>
    /// <param name="apiKey">CurseForge API key. See https://docs.curseforge.com/.</param>
    /// <param name="http">HttpClient the caller retains and disposes.</param>
    /// <param name="config">Optional configuration.</param>
    public CurseForgeModProvider(string apiKey, HttpClient http, ReLibModsConfig? config = null)
        : this(http, config, ownsClient: false, apiKey: apiKey)
    {
    }

    private void ApplyApiKey(HttpRequestMessage request)
    {
        // Respect a key the caller already put on the client or the request; the per-request
        // path exists for a shared transport that must not carry the credential by default.
        if (!string.IsNullOrWhiteSpace(_apiKey) &&
            !_http.DefaultRequestHeaders.Contains("X-Api-Key") &&
            !request.Headers.Contains("X-Api-Key"))
            request.Headers.TryAddWithoutValidation("X-Api-Key", _apiKey);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ModSearchResult>> SearchAsync(
        string query, int limit = 20, int offset = 0, string? mcVersion = null, string? loader = null, CancellationToken ct = default)
    {
        EnsureApiKeyConfigured();

        // Clamp before the cache key is built so the key and the actual request agree
        // (the endpoint applies the same 10000 - pageSize upper bound).
        limit = Math.Clamp(limit, 1, 50);
        offset = Math.Clamp(offset, 0, 10_000 - limit);
        return await _core.SearchCachedAsync(query, limit, offset, mcVersion, loader, async fetchCt =>
        {
            var url = CurseForgeEndpoints.Search(query, limit, offset, mcVersion, loader);
            var body = await _core.GetJsonAsync<CurseForgeSearchResponse>(url, JsonOptions, fetchCt)
                .ConfigureAwait(false);

            return body?.Data
                ?.Where(m => m.IsAvailable)
                .Select(MapSearchResult)
                .ToList()
                .AsReadOnly() ?? [];
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<ModVersionCandidate>> GetVersionsAsync(
        string projectId, CancellationToken ct = default)
    {
        EnsureApiKeyConfigured();

        if (!int.TryParse(projectId, out var modId))
            return [];

        try
        {
            var files = await FetchAllFileDataAsync(modId, ct).ConfigureAwait(false);
            return files.Select(MapCandidate).ToList().AsReadOnly();
        }
        catch (ModProviderException ex) when (ex.HttpStatusCode == 404)
        {
            // Unknown mod — no versions, not an error.
            return [];
        }
    }

    /// <inheritdoc/>
    /// <exception cref="CurseForgeDistributionBlockedException">The matching file may not be
    /// distributed by third-party clients. The mod exists and a version matched — it simply
    /// has to be downloaded by hand from <see cref="CurseForgeDistributionBlockedException.ModWebsiteUrl"/>.</exception>
    public async Task<Mod?> GetLatestVersionAsync(
        string projectId, string mcVersion, string? loader, CancellationToken ct = default)
    {
        var candidates = await GetVersionsAsync(projectId, ct).ConfigureAwait(false);
        if (candidates.Count == 0)
            return null;

        var latest = ModProviderCore.SelectLatest(candidates, mcVersion, loader);
        if (latest == null)
            return null;

        await EnsureDistributionAllowedAsync(projectId, latest, ct).ConfigureAwait(false);
        return MapCandidateToMod(latest, projectId, mcVersion, loader);
    }

    /// <inheritdoc/>
    /// <exception cref="CurseForgeDistributionBlockedException">The file may not be
    /// distributed by third-party clients. Distinct from "not found" (which returns null) and
    /// from <see cref="ModProviderException"/>: the lookup succeeded, and the answer is that
    /// the file has to be downloaded by hand from the mod's own page.</exception>
    public async Task<Mod?> GetFileAsync(
        string projectId, string fileId, CancellationToken ct = default)
    {
        EnsureApiKeyConfigured();

        if (!int.TryParse(projectId, out var modId) || !int.TryParse(fileId, out var fId))
            return null;

        var url = CurseForgeEndpoints.File(modId, fId);
        CurseForgeFileResponse? body;
        try
        {
            body = await _core.GetJsonAsync<CurseForgeFileResponse>(url, JsonOptions, ct)
                .ConfigureAwait(false);
        }
        catch (ModProviderException ex) when (ex.HttpStatusCode == 404)
        {
            // Unknown file — report as not found.
            return null;
        }

        if (body?.Data == null)
            return null;

        var candidate = MapCandidate(body.Data);
        await EnsureDistributionAllowedAsync(projectId, candidate, ct).ConfigureAwait(false);
        return MapCandidateToMod(candidate, projectId);
    }

    /// <summary>Reads one file's canonical metadata, including exact size, published digests, the
    /// owning project's class id and declared dependencies. Returns null when the file does not
    /// exist; a file whose author withheld third-party distribution is returned with a null
    /// <see cref="CurseForgeFileMetadata.DownloadUrl"/> so the caller decides its own refusal.</summary>
    /// <param name="projectId">The owning project's numeric id.</param>
    /// <param name="fileId">The file's numeric id.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<CurseForgeFileMetadata?> GetFileMetadataAsync(
        int projectId, int fileId, CancellationToken ct = default)
    {
        EnsureApiKeyConfigured();

        CurseForgeFileData? file;
        try
        {
            file = await FetchFileDataAsync(projectId, fileId, ct).ConfigureAwait(false);
        }
        catch (ModProviderException ex) when (ex.HttpStatusCode == 404)
        {
            return null;
        }
        if (file is null)
            return null;

        var project = await TryGetModAsync(projectId, ct).ConfigureAwait(false);
        return MapFileMetadata(file, project);
    }

    /// <summary>Reads every published file of a project as canonical metadata, newest first.
    /// Unknown projects return an empty list.</summary>
    /// <param name="projectId">The project's numeric id.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<IReadOnlyList<CurseForgeFileMetadata>> GetFileMetadataListAsync(
        int projectId, CancellationToken ct = default)
    {
        EnsureApiKeyConfigured();

        List<CurseForgeFileData> files;
        try
        {
            files = await FetchAllFileDataAsync(projectId, ct).ConfigureAwait(false);
        }
        catch (ModProviderException ex) when (ex.HttpStatusCode == 404)
        {
            return [];
        }

        // The class id lives on the project, not on a file. One best-effort read enriches every
        // file; a failed read leaves it null and the consumer falls back to the mods directory.
        var project = await TryGetModAsync(projectId, ct).ConfigureAwait(false);
        return files.Select(file => MapFileMetadata(file, project)).ToList().AsReadOnly();
    }

    private async Task<CurseForgeFileData?> FetchFileDataAsync(
        int projectId, int fileId, CancellationToken ct)
    {
        var body = await _core.GetJsonAsync<CurseForgeFileResponse>(
            CurseForgeEndpoints.File(projectId, fileId), JsonOptions, ct).ConfigureAwait(false);
        return body?.Data;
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

        if (!int.TryParse(mod.ProjectId, out var modId))
            return null;

        List<ModVersionCandidate> candidates;
        try
        {
            var files = await FetchAllFileDataAsync(modId, ct).ConfigureAwait(false);
            candidates = files.Select(MapCandidate).ToList();
        }
        catch (ModProviderException ex) when (ex.HttpStatusCode == 404)
        {
            // Mod removed upstream — unknown/infallible, not 'verified current'.
            return null;
        }
        if (candidates.Count == 0)
            return null;

        var latest = ModProviderCore.SelectLatest(candidates, mod.McVersion, mod.Loader);
        return latest != null && latest.Id != mod.FileId;
    }
    /// <summary>Release resources if the HttpClient was owned by this instance.</summary>
    public void Dispose()
    {
        if (_ownsClient)
            _http.Dispose();
    }

    private void EnsureApiKeyConfigured()
    {
        if (string.IsNullOrWhiteSpace(_apiKey) &&
            !_http.DefaultRequestHeaders.TryGetValues("X-Api-Key", out _))
            throw new InvalidOperationException("CurseForge API key not configured");
    }

    // ── Distribution policy ────────────────────────────

    /// <summary>Refuse to resolve a downloadable <see cref="Mod"/> for a file CurseForge
    /// declines to serve to third-party clients.
    /// <para>Two independent signals mean the same thing. The project's
    /// <c>allowModDistribution: false</c> is its author's explicit opt-out, and a null
    /// <c>downloadUrl</c> is the Core API withholding the artifact. Either one is honoured;
    /// both are reported together when both are present.</para>
    /// <para>Costs one extra request: <c>allowModDistribution</c> and <c>links.websiteUrl</c>
    /// live only on the mod object, never on a file response. The lookup is best-effort — when
    /// it fails, a file the API did publish a URL for stays resolvable, because a published
    /// URL is itself the API's authorization, while a withheld URL already blocks on its own
    /// and needs no mod object.</para></summary>
    /// <exception cref="CurseForgeDistributionBlockedException">Distribution is blocked.</exception>
    private async Task EnsureDistributionAllowedAsync(
        string projectId, ModVersionCandidate candidate, CancellationToken ct)
    {
        var reason = string.IsNullOrEmpty(candidate.DownloadUrl)
            ? CurseForgeDistributionBlockReason.NoDownloadUrl
            : CurseForgeDistributionBlockReason.None;

        var mod = int.TryParse(projectId, out var modId)
            ? await TryGetModAsync(modId, ct).ConfigureAwait(false)
            : null;

        if (mod?.AllowModDistribution == false)
            reason |= CurseForgeDistributionBlockReason.AuthorOptedOut;

        if (reason == CurseForgeDistributionBlockReason.None)
            return;

        throw new CurseForgeDistributionBlockedException(
            reason,
            projectId,
            modName: mod?.Name,
            modWebsiteUrl: mod?.Links?.WebsiteUrl,
            fileId: candidate.Id,
            fileName: candidate.FileName);
    }

    /// <summary>Fetch the mod (project) object, or null when it cannot be read. Never throws:
    /// this lookup only enriches the distribution decision and the manual-download hint, so a
    /// 404, an API error, or an unexpected payload must not turn a working resolution into a
    /// failure.</summary>
    private async Task<CurseForgeModData?> TryGetModAsync(int modId, CancellationToken ct)
    {
        try
        {
            var body = await _core.GetJsonAsync<CurseForgeModResponse>(
                CurseForgeEndpoints.Mod(modId), JsonOptions, ct).ConfigureAwait(false);
            return body?.Data;
        }
        catch (ModProviderException)
        {
            return null;
        }
        catch (JsonException)
        {
            // A required DTO member missing from the payload — same outcome: unknown policy.
            return null;
        }
    }

    // ── Endpoints + JSON mapping only ──────────────────────────

    /// <summary>Build the HttpClient for the API-key constructor.
    /// <para>Deliberately leaves the User-Agent unset: the instance constructor applies
    /// <see cref="ReLibModsConfig.UserAgent"/>, which is the one place this library's HTTP
    /// identity is composed. A literal here produced a second, stale identity that silently
    /// won over the caller's configured value, because the constructor only fills the header
    /// in when the client does not already carry one.</para></summary>
    private static HttpClient CreateHttpClient(string apiKey)
    {
        var client = new HttpClient { BaseAddress = new Uri(CurseForgeEndpoints.BaseUrl) };
        client.DefaultRequestHeaders.Add("X-Api-Key", apiKey);
        return client;
    }

    private static ModSearchResult MapSearchResult(CurseForgeModData mod)
    {
        var author = mod.Authors?.FirstOrDefault()?.Name ?? "Unknown";
        var latestVersion = mod.LatestFiles?.FirstOrDefault()?.DisplayName;
        var gameVersions = mod.LatestFiles?.FirstOrDefault()?.GameVersions ?? [];

        return new ModSearchResult
        {
            ProjectId = mod.Id.ToString(CultureInfo.InvariantCulture),
            Name = mod.Name,
            Description = mod.Summary,
            Author = author,
            Source = ModSource.CurseForge,
            IconUrl = mod.Logo?.ThumbnailUrl ?? mod.Logo?.Url,
            Versions = gameVersions,
            LatestVersion = latestVersion,
            LatestVersionId = mod.LatestFiles?.FirstOrDefault()?.Id.ToString(CultureInfo.InvariantCulture),
            Downloads = (int)mod.DownloadCount,
            Categories = mod.Categories?.Select(c => c.Name).ToList() ?? [],
        };
    }

    /// <summary>Loader names CurseForge reports as entries in a file's <c>gameVersions</c>
    /// array (kept in sync with <see cref="CurseForgeEndpoints.LoaderToType"/>).</summary>
    private static readonly string[] KnownLoaderNames =
        ["forge", "cauldron", "liteloader", "fabric", "quilt", "neoforge", "bukkit", "spigot", "sponge", "modloader"];

    private static ModVersionCandidate MapCandidate(CurseForgeFileData file)
    {
        var hashes = MapHashes(file.Hashes);
        hashes.TryGetValue("sha1", out var sha1);
        hashes.TryGetValue("sha256", out var sha256);

        // Loader names appear as entries in gameVersions ("Forge", "Fabric", ...) —
        // extract them so the loader filter in SelectLatest actually applies.
        var loaders = (file.GameVersions ?? [])
            .Select(gv => gv.ToLowerInvariant())
            .Where(gv => KnownLoaderNames.Contains(gv, StringComparer.Ordinal))
            .ToList()
            .AsReadOnly();

        return new ModVersionCandidate
        {
            Id = file.Id.ToString(CultureInfo.InvariantCulture),
            DisplayName = file.DisplayName,
            FileName = file.FileName,
            DownloadUrl = file.DownloadUrl,
            Sha1 = sha1,
            Sha256 = sha256,
            GameVersions = file.GameVersions ?? [],
            Loaders = loaders,
            PublishedAt = file.FileDate,
        };
    }

    private static CurseForgeFileMetadata MapFileMetadata(
        CurseForgeFileData file, CurseForgeModData? project)
    {
        var facets = file.GameVersions ?? [];
        var loaders = facets
            .Where(IsLoaderFacet)
            .Select(facet => facet.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList()
            .AsReadOnly();
        var gameVersions = facets
            .Where(facet => !IsLoaderFacet(facet))
            .Distinct(StringComparer.Ordinal)
            .ToList()
            .AsReadOnly();

        return new CurseForgeFileMetadata
        {
            ProjectId = file.ModId,
            FileId = file.Id,
            FileName = file.FileName,
            DisplayName = file.DisplayName,
            ExactSize = file.FileLength,
            Hashes = MapHashes(file.Hashes),
            DownloadUrl = file.DownloadUrl,
            ProvenanceUrl = CurseForgeEndpoints.File(file.ModId, file.Id),
            ClassId = project?.ClassId,
            GameVersions = gameVersions,
            Loaders = loaders,
            Dependencies = (file.Dependencies ?? [])
                .Select(dependency => new CurseForgeFileDependency(
                    dependency.ModId, dependency.RelationType))
                .ToList()
                .AsReadOnly(),
            PublishedAt = file.FileDate,
        };
    }

    private static IReadOnlyDictionary<string, string> MapHashes(
        IReadOnlyList<CurseForgeHash>? hashes)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var sha1 = hashes?.FirstOrDefault(h =>
            h.Algo == 1 && !string.IsNullOrWhiteSpace(h.Value));
        if (sha1 is not null)
            result["sha1"] = sha1.Value.ToLowerInvariant();

        // CurseForge's algo 2 is MD5, not SHA-256. Exposing a 32-hex MD5 digest under the
        // Sha256 key would make every later verification fail; only accept a 64-hex value if
        // the API ever starts publishing SHA-256 under that id.
        var sha256 = hashes?.FirstOrDefault(h =>
            h.Algo == 2 && h.Value.Length == 64);
        if (sha256 is not null)
            result["sha256"] = sha256.Value.ToLowerInvariant();

        return result;
    }

    private static bool IsLoaderFacet(string facet)
        => KnownLoaderNames.Contains(facet.ToLowerInvariant(), StringComparer.Ordinal);

    /// <summary>Fetch every file page of a project. Files are returned newest-first by the
    /// API; a single page can miss the newest match for projects with many files.</summary>
    private async Task<List<CurseForgeFileData>> FetchAllFileDataAsync(
        int modId, CancellationToken ct)
    {
        const int pageSize = 50;
        var files = new List<CurseForgeFileData>();

        // The API refuses index+pageSize > 10000; CurseForgeEndpoints clamps offset there.
        // For projects with >=10000 files the offset stops advancing and a full page is
        // returned every call, so a plain 'Count < pageSize' loop would spin forever.
        // Guard on a repeated page start to terminate deterministically.
        string? lastPageFirst = null;

        for (var offset = 0; ; offset += pageSize)
        {
            var url = CurseForgeEndpoints.ModFiles(modId, limit: pageSize, offset);
            var body = await _core.GetJsonAsync<CurseForgeFilesResponse>(url, JsonOptions, ct)
                .ConfigureAwait(false);

            if (body?.Data == null || body.Data.Count == 0)
                break;

            var pageFirst = body.Data[0].Id.ToString(CultureInfo.InvariantCulture);
            if (pageFirst == lastPageFirst)
                break; // No progress — offset is pinned at the index cap.
            lastPageFirst = pageFirst;

            files.AddRange(body.Data);
            if (body.Data.Count < pageSize)
                break; // Last page
        }

        return files;
    }

    /// <summary>Map a resolved candidate onto a <see cref="Mod"/>. Callers must have passed
    /// the candidate through <see cref="EnsureDistributionAllowedAsync"/> first, which is what
    /// guarantees a download URL is present — a missing URL is a blocked distribution, and
    /// returning null for it here would have made an author's opt-out read as "not found".</summary>
    private static Mod MapCandidateToMod(
        ModVersionCandidate candidate, string projectId, string? mcVersion = null, string? loader = null)
    {
        return new Mod
        {
            Id = $"{ModSource.CurseForge}:{projectId}",
            Name = candidate.DisplayName,
            FileName = candidate.FileName,
            Source = ModSource.CurseForge,
            Version = candidate.DisplayName,
            ProjectId = projectId,
            FileId = candidate.Id,
            DownloadUrl = candidate.DownloadUrl,
            Sha1 = candidate.Sha1,
            Sha256 = candidate.Sha256,
            // Carry the resolution context so later update checks re-filter by the same
            // MC version/loader (falls back to the candidate's own tags when no explicit
            // context is available, e.g. GetFileAsync).
            McVersion = mcVersion ?? candidate.GameVersions?.FirstOrDefault(),
            Loader = loader ?? candidate.Loaders?.FirstOrDefault(),
        };
    }
}
