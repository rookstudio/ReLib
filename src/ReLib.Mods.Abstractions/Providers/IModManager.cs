using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Abstractions.Providers;

/// <summary>Contract for installing, removing, and querying mods in a game instance.</summary>
public interface IModManager
{
    /// <summary>Install a mod from a provider into the instance's mods directory.</summary>
    /// <param name="provider">The mod provider to download from.</param>
    /// <param name="projectId">Provider project ID (slug for Modrinth, numeric ID for CurseForge).</param>
    /// <param name="fileId">Optional specific file/version ID. When null, the latest matching version is resolved.</param>
    /// <param name="mcVersion">Minecraft version for version resolution (e.g. "1.21").</param>
    /// <param name="loader">Mod loader (fabric, forge, quilt, neoforge) for version resolution. Null disables loader filtering.</param>
    /// <param name="modsDir">Path to the instance's mods directory.</param>
    /// <param name="progress">Optional download progress callback (0.0–100.0).</param>
    /// <param name="manifestPath">Optional manifest file path. Defaults to <c>{modsDir}/{config.ManifestFileName}</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Installed mod metadata.</returns>
    /// <exception cref="ModNotFoundException">Project or version not found on the provider.</exception>
    /// <exception cref="ModDownloadException">Download failed.</exception>
    /// <exception cref="ModProviderException">Provider is unreachable.</exception>
    Task<Mod> InstallModAsync(
        IModProvider provider,
        string projectId,
        string? fileId,
        string mcVersion,
        string? loader,
        string modsDir,
        IProgress<double>? progress = null,
        string? manifestPath = null,
        CancellationToken ct = default);

    /// <summary>Install a mod from an existing file on disk.</summary>
    /// <param name="filePath">Path to the .jar or .jar.disabled file.</param>
    /// <param name="modsDir">Target instance mods directory.</param>
    /// <param name="manifestPath">Optional manifest file path. Defaults to <c>{modsDir}/{config.ManifestFileName}</c>.</param>
    /// <param name="source">Source to record for the installed mod (Manual by default;
    /// pass <c>MrPack</c> when installing mods extracted from a modpack). The mod's own
    /// name/version are read from the jar metadata when available.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Installed mod metadata with computed SHA-1 and SHA-256 hashes.</returns>
    /// <exception cref="FileNotFoundException">Source file does not exist.</exception>
    Task<Mod> InstallModFromFileAsync(
        string filePath, string modsDir, string? manifestPath = null, ModSource? source = null,
        CancellationToken ct = default);

    /// <summary>Remove a mod from an instance by mod ID (format: "source:projectId").</summary>
    /// <param name="modId">Mod identifier in the manifest.</param>
    /// <param name="modsDir">Instance mods directory.</param>
    /// <param name="manifestPath">Optional manifest file path. Defaults to <c>{modsDir}/{config.ManifestFileName}</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if the mod was found and removed, false if not found.</returns>
    Task<bool> RemoveModAsync(
        string modId, string modsDir, string? manifestPath = null, CancellationToken ct = default);

    /// <summary>Remove a mod by exact filename.</summary>
    /// <param name="fileName">Filename in the mods directory.</param>
    /// <param name="modsDir">Instance mods directory.</param>
    /// <param name="manifestPath">Optional manifest file path. Defaults to <c>{modsDir}/{config.ManifestFileName}</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if the file was deleted or the mod was removed from manifest.</returns>
    Task<bool> RemoveModByFileAsync(
        string fileName, string modsDir, string? manifestPath = null, CancellationToken ct = default);

    /// <summary>List all installed mods in the mods directory.</summary>
    /// <param name="modsDir">Instance mods directory.</param>
    /// <param name="manifestPath">Optional manifest file path. Defaults to <c>{modsDir}/{config.ManifestFileName}</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>List of mod metadata. Falls back to scanning .jar files if manifest is missing.</returns>
    Task<IReadOnlyList<Mod>> ListModsAsync(
        string modsDir, string? manifestPath = null, CancellationToken ct = default);

    /// <summary>Get metadata for a single mod by ID.</summary>
    /// <param name="modId">Mod identifier (format: "source:projectId" or "manual:filename").</param>
    /// <param name="modsDir">Instance mods directory.</param>
    /// <param name="manifestPath">Optional manifest file path. Defaults to <c>{modsDir}/{config.ManifestFileName}</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Mod metadata, or null if not found.</returns>
    Task<Mod?> GetModAsync(
        string modId, string modsDir, string? manifestPath = null, CancellationToken ct = default);

    /// <summary>Enable or disable a mod: toggles IsEnabled and renames the jar to/from "x.jar.disabled".</summary>
    /// <param name="modId">Mod identifier in the manifest.</param>
    /// <param name="enabled">True to enable, false to disable.</param>
    /// <param name="modsDir">Instance mods directory.</param>
    /// <param name="manifestPath">Optional manifest file path. Defaults to <c>{modsDir}/{config.ManifestFileName}</c>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if the mod was found and its state changed, false if not found.</returns>
    Task<bool> SetModEnabledAsync(
        string modId, bool enabled, string modsDir, string? manifestPath = null,
        CancellationToken ct = default);

    /// <summary>Check for updates using the given provider.</summary>
    /// <param name="mod">The currently installed mod.</param>
    /// <param name="provider">Provider to check against. Should match the mod's source.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>True if update available, false if latest, null if check not possible.</returns>
    Task<bool?> CheckForUpdateAsync(Mod mod, IModProvider provider, CancellationToken ct = default);

    /// <summary>Find a registered provider by its mod source.</summary>
    IModProvider? GetProvider(ModSource source);
}
