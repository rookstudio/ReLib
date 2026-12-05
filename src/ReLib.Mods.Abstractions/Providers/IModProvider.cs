using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Abstractions.Providers;

/// <summary>Contract for a mod distribution platform (Modrinth, CurseForge, etc.).</summary>
public interface IModProvider
{
    /// <summary>Identifies which provider this is.</summary>
    ModSource Source { get; }

    /// <summary>Returns true if this provider can handle the given mod (same source).</summary>
    /// <param name="mod">Mod whose source is compared with this provider's.</param>
    bool CanHandle(Mod mod)
    {
        ArgumentNullException.ThrowIfNull(mod);
        return mod.Source == Source;
    }

    /// <summary>Search mods by query string.</summary>
    /// <param name="query">Search terms.</param>
    /// <param name="limit">Maximum results to return (1–100).</param>
    /// <param name="offset">Number of results to skip (for pagination).</param>
    /// <param name="mcVersion">Filter by Minecraft version (e.g. "1.21"). Null for any.</param>
    /// <param name="loader">Filter by mod loader ("fabric", "forge", "quilt", "neoforge"). Null for any.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>List of search results. Empty if no matches.</returns>
    /// <exception cref="ModProviderException">Provider is unreachable or returns an error.</exception>
    Task<IReadOnlyList<ModSearchResult>> SearchAsync(string query, int limit = 20, int offset = 0, string? mcVersion = null, string? loader = null, CancellationToken ct = default);

    /// <summary>Get the latest version of a project matching the given Minecraft version and loader.</summary>
    /// <param name="projectId">Provider project ID (slug for Modrinth, numeric ID for CurseForge).</param>
    /// <param name="mcVersion">Minecraft version (e.g. "1.21").</param>
    /// <param name="loader">Mod loader: "fabric", "forge", "quilt", "neoforge", or null for any.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Mod metadata, or null if no matching version found.</returns>
    /// <exception cref="ModProviderException">Provider is unreachable or returns an error.</exception>
    Task<Mod?> GetLatestVersionAsync(string projectId, string mcVersion, string? loader, CancellationToken ct = default);

    /// <summary>List all versions of a project, newest first. Neutral ModVersionCandidate shape.</summary>
    /// <param name="projectId">Provider project ID (slug for Modrinth, numeric ID for CurseForge).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>All known versions of the project, or an empty list when the project is unknown.</returns>
    /// <exception cref="ModProviderException">Provider is unreachable or returns an error.</exception>
    Task<IReadOnlyList<ModVersionCandidate>> GetVersionsAsync(string projectId, CancellationToken ct = default);

    /// <summary>Get a specific file/version by provider file ID.</summary>
    /// <param name="projectId">Provider project ID.</param>
    /// <param name="fileId">Provider file/version ID.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Mod metadata, or null if not found.</returns>
    /// <exception cref="ModProviderException">Provider is unreachable or returns an error.</exception>
    Task<Mod?> GetFileAsync(string projectId, string fileId, CancellationToken ct = default);

    /// <summary>Open a read stream for downloading the mod file.</summary>
    /// <param name="mod">Mod metadata (must have DownloadUrl populated).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Stream to read the file content from.</returns>
    /// <exception cref="ModNotFoundException">Mod has no download URL.</exception>
    /// <exception cref="ModDownloadException">Download failed.</exception>
    Task<Stream> OpenDownloadStreamAsync(Mod mod, CancellationToken ct = default);

    /// <summary>Check if a newer version of the mod exists.</summary>
    /// <param name="mod">The currently installed mod.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if a newer version exists, false if current is latest, null if check is impossible.</returns>
    /// <exception cref="ModProviderException">Provider is unreachable or returns an error.</exception>
    Task<bool?> CheckForUpdateAsync(Mod mod, CancellationToken ct = default);
}
