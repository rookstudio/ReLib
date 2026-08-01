namespace ReLib.Meta.Abstractions.Libraries;

/// <summary>One library (Maven artifact) used at launch.</summary>
public sealed record LibraryEntry
{
    /// <summary>Maven coordinate "groupId:artifactId:version".</summary>
    public required string Name { get; init; }

    /// <summary>Explicit download URL (Type A: direct artifact URL).</summary>
    public string? Url { get; init; }

    /// <summary>Base Maven URL (Type B: for Maven coordinate resolution).</summary>
    public string? MavenBaseUrl { get; init; }

    /// <summary>Alternate base URLs tried when the primary URL returns 404.
    /// Set by metadata sources that know mirror/fallback repositories.
    /// Each URL is used as a Maven base URL (same path is appended).</summary>
    public IReadOnlyList<string>? FallbackBaseUrls { get; init; }

    /// <summary>SHA-1 hash of the artifact.</summary>
    public string? Sha1 { get; init; }

    /// <summary>SHA-256 hash of the artifact.</summary>
    public string? Sha256 { get; init; }

    /// <summary>Artifact size in bytes.</summary>
    public long? Size { get; init; }

    /// <summary>Native extraction spec (if library has platform-specific classifiers).</summary>
    public NativeLibrarySpec? Natives { get; init; }

    /// <summary>OS/feature rules determining if this library is included.</summary>
    public IReadOnlyList<LaunchRule> Rules { get; init; } = [];

    /// <summary>Files to exclude from native extraction.</summary>
    public IReadOnlyList<string> ExtractExcludes { get; init; } = [];

    /// <summary>Classifier-specific artifact downloads (e.g. natives). Key is the classifier
    /// string (e.g. "natives-linux", "natives-windows"), value is the artifact descriptor.
    /// Populated from metadata sources that carry per-classifier URLs and hashes (meta-launcher's
    /// downloads.classifiers). When present, native extraction uses these URLs and hashes
    /// instead of deriving them from the Maven coordinate or the main artifact URL.</summary>
    public IReadOnlyDictionary<string, ClassifierEntry>? Classifiers { get; init; }

    // Factory methods

    /// <summary>Type A: direct artifact URL with optional hash verification.
    /// The caller must normalize the coordinate name to carry the correct extension
    /// (e.g. append <c>@zip</c>) when the on-disk extension differs from <c>.jar</c>.
    /// This keeps the abstraction free of raw path overrides.</summary>
    public static LibraryEntry FromDirectUrl(
        string name, string url, string? sha1 = null, string? sha256 = null, long? size = null)
        => new() { Name = name, Url = url, Sha1 = sha1, Sha256 = sha256, Size = size };

    /// <summary>Types B/C: Maven coordinate with optional base URL.
    /// Default base URL is DefaultRepositories.LibrariesMinecraftNet when null.</summary>
    public static LibraryEntry FromMavenCoordinate(
        string name, string? mavenBaseUrl = null)
        => new() { Name = name, MavenBaseUrl = mavenBaseUrl };
}

/// <summary>OS/feature rule for library inclusion.</summary>
public sealed record LaunchRule
{
    /// <summary>"allow" or "disallow".</summary>
    public required string Action { get; init; }

    /// <summary>OS restriction (optional): "linux", "windows", "osx", "osx-arm64", etc.</summary>
    public string? OsName { get; init; }

    /// <summary>Architecture restriction (optional): "x86", "x64", "arm64".</summary>
    public string? OsArch { get; init; }

    /// <summary>Feature flag (optional): e.g. "is_demo_user", "has_custom_resolution".</summary>
    public string? Feature { get; init; }
}

/// <summary>Describes a classifier-specific artifact download, e.g. a platform-native variant.
/// Carried by <see cref="LibraryEntry.Classifiers"/> for library entries that have
/// per-classifier metadata (meta-launcher's downloads.classifiers).</summary>
public sealed record ClassifierEntry
{
    /// <summary>Download URL for this classifier variant.</summary>
    public required string Url { get; init; }

    /// <summary>SHA-1 hash of the classifier artifact. Null = skip verification.</summary>
    public string? Sha1 { get; init; }

    /// <summary>On-disk relative path for this classifier (from metadata).</summary>
    public string? Path { get; init; }

    /// <summary>File size in bytes. 0 = unknown.</summary>
    public long? Size { get; init; }
}
