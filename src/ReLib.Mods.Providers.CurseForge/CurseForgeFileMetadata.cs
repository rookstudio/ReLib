namespace ReLib.Mods.Providers.CurseForge;

/// <summary>One CurseForge file resolved to everything a launcher needs to plan a governed
/// download: its exact size, published digests, credential-free URL and provenance, the owning
/// project's class id, and the dependency edges the publisher declared. Distribution policy is
/// visible rather than hidden: <see cref="DownloadUrl"/> is null exactly when CurseForge withholds
/// the artifact, so each caller can either refuse the file or skip it with its own wording.</summary>
public sealed record CurseForgeFileMetadata
{
    /// <summary>The owning project's numeric id.</summary>
    public required int ProjectId { get; init; }

    /// <summary>The file's numeric id within the project.</summary>
    public required int FileId { get; init; }

    /// <summary>The published file name, used as the download's leaf and install target.</summary>
    public required string FileName { get; init; }

    /// <summary>The publisher's display name for the file.</summary>
    public required string DisplayName { get; init; }

    /// <summary>The exact byte length the download is bounded to.</summary>
    public required long ExactSize { get; init; }

    /// <summary>Published digests keyed by algorithm (<c>sha1</c>/<c>sha256</c>); empty when the
    /// API published none.</summary>
    public required IReadOnlyDictionary<string, string> Hashes { get; init; }

    /// <summary>The credential-free download URL, or null when the author opted out of
    /// third-party distribution and the API withheld it.</summary>
    public string? DownloadUrl { get; init; }

    /// <summary>The API address that names this exact file, used as provenance.</summary>
    public string? ProvenanceUrl { get; init; }

    /// <summary>The owning project's class id (6 mod, 12 resource pack, 6552 shader pack), or
    /// null when the project object could not be read.</summary>
    public int? ClassId { get; init; }

    /// <summary>Minecraft versions the file declares, with loader facets removed.</summary>
    public IReadOnlyList<string> GameVersions { get; init; } = [];

    /// <summary>Loader names the file declares (<c>forge</c>, <c>fabric</c>, …).</summary>
    public IReadOnlyList<string> Loaders { get; init; } = [];

    /// <summary>The dependencies the publisher declared for this file.</summary>
    public IReadOnlyList<CurseForgeFileDependency> Dependencies { get; init; } = [];

    /// <summary>Publication timestamp.</summary>
    public DateTime PublishedAt { get; init; }
}

/// <summary>One dependency edge declared by a CurseForge file. The relation type is the API's own
/// enumeration; callers map the values they understand and treat the rest as unknown rather than
/// guessing a closure.</summary>
/// <param name="ProjectId">The related project's numeric id.</param>
/// <param name="RelationType">The API relation type (3 required, 5 incompatible, others optional
/// or informational).</param>
public sealed record CurseForgeFileDependency(int ProjectId, int RelationType);
