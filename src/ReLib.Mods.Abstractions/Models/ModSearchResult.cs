namespace ReLib.Mods.Abstractions.Models;

/// <summary>Result from searching a mod provider. Used for browsing and discovery.</summary>
public sealed record ModSearchResult
{
    /// <summary>Provider project ID (Modrinth slug or CurseForge numeric mod ID).</summary>
    public required string ProjectId { get; init; }

    /// <summary>Display name of the project.</summary>
    public required string Name { get; init; }

    /// <summary>Short project description (first paragraph).</summary>
    public required string Description { get; init; }

    /// <summary>Author/creator name.</summary>
    public required string Author { get; init; }

    /// <summary>Provider this result came from.</summary>
    public required ModSource Source { get; init; }

    /// <summary>URL to the project icon/thumbnail.</summary>
    public string? IconUrl { get; init; }

    /// <summary>Available Minecraft version strings this mod supports.</summary>
    public IReadOnlyList<string> Versions { get; init; } = [];

    /// <summary>Latest mod version string.</summary>
    public string? LatestVersion { get; init; }

    /// <summary>Provider file/version ID of the latest version (usable as <c>--version</c>).</summary>
    public string? LatestVersionId { get; init; }

    /// <summary>Total download count across all versions.</summary>
    public int Downloads { get; init; }

    /// <summary>Categories/tags on the project.</summary>
    public IReadOnlyList<string> Categories { get; init; } = [];
}
