using ReLib.Mods.Abstractions.Providers;

namespace ReLib.Mods.Abstractions.Models;

/// <summary>Represents a single mod installed in a game instance.</summary>
public sealed record Mod
{
    /// <summary>Unique identifier within the instance.
    /// For provider-sourced mods, format is <c>"{source}:{projectId}"</c>.
    /// For manual mods, format is <c>"manual:{filename}"</c>.</summary>
    public required string Id { get; init; }

    /// <summary>Display name of the mod.</summary>
    public required string Name { get; init; }

    /// <summary>Filename as stored in the mods directory (e.g. <c>"jei-1.21-fabric.jar"</c>).</summary>
    public required string FileName { get; init; }

    /// <summary>Source of the mod (Modrinth, CurseForge, or manual).</summary>
    public required ModSource Source { get; init; }

    /// <summary>Human-readable version string (e.g. <c>"1.21.5.9"</c>).</summary>
    public string? Version { get; init; }

    /// <summary>Provider project ID (Modrinth slug or CurseForge numeric mod ID).</summary>
    public string? ProjectId { get; init; }

    /// <summary>Provider file/version ID for update checking.</summary>
    public string? FileId { get; init; }

    /// <summary>Direct download URL for the mod file.</summary>
    public string? DownloadUrl { get; init; }

    /// <summary>SHA-1 hash of the mod file in lowercase hex.</summary>
    public string? Sha1 { get; init; }

    /// <summary>SHA-256 hash of the mod file in lowercase hex.</summary>
    public string? Sha256 { get; init; }

    /// <summary>SHA-512 hash of the mod file in lowercase hex.</summary>
    public string? Sha512 { get; init; }

    /// <summary>Minecraft version this mod was resolved/installed for (e.g. <c>"1.21.1"</c>).
    /// Null for manual installs or when resolution had no version context.</summary>
    public string? McVersion { get; init; }

    /// <summary>Mod loader this mod was resolved/installed for (<c>fabric</c>, <c>forge</c>, ...).
    /// Null when no loader filter applied.</summary>
    public string? Loader { get; init; }

    /// <summary>Whether the mod is enabled (loaded on next game launch).</summary>
    public bool IsEnabled { get; init; } = true;

    /// <summary>Returns true if the given provider can handle this mod (same source).</summary>
    /// <param name="provider">Provider to test against this mod's source.</param>
    public bool CanHandle(IModProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return provider.CanHandle(this);
    }
}
