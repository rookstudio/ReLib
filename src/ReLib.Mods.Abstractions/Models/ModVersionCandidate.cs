namespace ReLib.Mods.Abstractions.Models;

/// <summary>
/// A provider-specific version, normalized for the core's version filtering.
/// Adapters map their DTO (CurseForge file, Modrinth version) to this neutral shape;
/// <see cref="Providers.ModProviderCore.SelectLatest"/> does all filtering and picking.
/// </summary>
public sealed record ModVersionCandidate
{
    /// <summary>Provider file/version ID (used for update checks).</summary>
    public required string Id { get; init; }

    /// <summary>Human-readable name of the version (e.g. "JEI-1.21.jar").</summary>
    public required string DisplayName { get; init; }

    /// <summary>Filename of the mod artifact (e.g. "jei-1.21-2.0.jar").</summary>
    public required string FileName { get; init; }

    /// <summary>Version string as reported by the provider (e.g. "2.0").</summary>
    public string? VersionNumber { get; init; }

    /// <summary>Direct download URL for the artifact.</summary>
    public string? DownloadUrl { get; init; }

    /// <summary>SHA-1 hash of the artifact, if reported.</summary>
    public string? Sha1 { get; init; }

    /// <summary>SHA-256 hash of the artifact, if reported.</summary>
    public string? Sha256 { get; init; }

    /// <summary>SHA-512 hash of the artifact, if reported.</summary>
    public string? Sha512 { get; init; }

    /// <summary>Minecraft versions this artifact supports.</summary>
    public IReadOnlyList<string> GameVersions { get; init; } = [];

    /// <summary>Mod loaders this artifact supports (fabric, forge, ...). Empty when the
    /// provider does not report loaders.</summary>
    public IReadOnlyList<string> Loaders { get; init; } = [];

    /// <summary>Publication date; used to pick the most recent match.</summary>
    public DateTime PublishedAt { get; init; }
}
