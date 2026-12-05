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
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Create a CurseForge provider with a pre-configured HttpClient (must have X-Api-Key set).</summary>
    /// <param name="http">HttpClient. Must have the <c>X-Api-Key</c> header set. Provider endpoints
    /// are absolute, so the caller's BaseAddress is never modified; the caller retains ownership
    /// unless <paramref name="ownsClient"/> is true.</param>
    /// <param name="config">Optional configuration.</param>
    /// <param name="ownsClient">If true, disposes the HttpClient on Dispose().</param>
    public CurseForgeModProvider(HttpClient http, ReLibModsConfig? config = null, bool ownsClient = false)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _ownsClient = ownsClient;
        var cfg = config ?? new ReLibModsConfig();
        _core = new ModProviderCore(http, cfg, ModSource.CurseForge);
        // The API requires a caller-identifying User-Agent; apply the configured value
        // when the injected client does not already set one.
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(cfg.UserAgent);
    }

    /// <summary>Create a CurseForge provider with automatic HttpClient setup.</summary>
    /// <param name="apiKey">CurseForge API key. See https://docs.curseforge.com/.</param>
    /// <param name="config">Optional configuration.</param>
    public CurseForgeModProvider(string apiKey, ReLibModsConfig? config = null)
        : this(CreateHttpClient(apiKey), config, ownsClient: true)
    {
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
            return await FetchAllFilesAsync(modId, ct).ConfigureAwait(false);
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
            candidates = await FetchAllFilesAsync(modId, ct).ConfigureAwait(false);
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
        if (!_http.DefaultRequestHeaders.TryGetValues("X-Api-Key", out _))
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
        var sha1 = file.Hashes?.FirstOrDefault(h => h.Algo == 1)?.Value;
        // CurseForge's algo 2 is MD5, not SHA-256. Exposing a 32-hex MD5 digest under the
        // Sha256 field would make every later verification fail; only accept a 64-hex value if
        // the API ever starts publishing SHA-256 under that id.
        var sha256 = file.Hashes?.FirstOrDefault(h => h.Algo == 2 && h.Value.Length == 64)?.Value;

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

    /// <summary>Fetch every file page of a project. Files are returned newest-first by the
    /// API; a single page can miss the newest match for projects with many files.</summary>
    private async Task<List<ModVersionCandidate>> FetchAllFilesAsync(int modId, CancellationToken ct)
    {
        const int pageSize = 50;
        var candidates = new List<ModVersionCandidate>();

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

            candidates.AddRange(body.Data.Select(MapCandidate));
            if (body.Data.Count < pageSize)
                break; // Last page
        }

        return candidates;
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
