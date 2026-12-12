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

    /// <summary>An absolute path to a jar already on this machine, for a component the metadata
    /// source does not publish. Such an entry is placed on the launch classpath by exactly this
    /// path, is never described as a download, and is never treated as a native payload. The
    /// caller owns the file's existence and confinement; the engine only consumes it.</summary>
    public string? LocalPath { get; init; }

    // Factory methods

    /// <summary>Type A: direct artifact URL with optional hash verification.
    /// The caller must normalize the coordinate name to carry the correct extension
    /// (e.g. append <c>@zip</c>) when the on-disk extension differs from <c>.jar</c>.
    /// This keeps the abstraction free of raw path overrides.</summary>
    public static LibraryEntry FromDirectUrl(
        string name, string url, string? sha1 = null, string? sha256 = null, long? size = null)
        => new() { Name = name, Url = url, Sha1 = sha1, Sha256 = sha256, Size = size };

    /// <summary>Types B/C: Maven coordinate with an optional base URL. A null base means
    /// "no base recorded" — consumers resolving a download URL substitute
    /// <see cref="MavenRepositories.LibrariesMinecraftNet"/>.</summary>
    public static LibraryEntry FromMavenCoordinate(
        string name, string? mavenBaseUrl = null)
        => new() { Name = name, MavenBaseUrl = mavenBaseUrl };
}

/// <summary>OS/feature rule for library and argument inclusion.
/// <para>A rule matches when every constraint it carries is satisfied; a rule with no
/// constraints matches unconditionally. Matching decides only <em>whether the rule applies</em> —
/// <see cref="Action"/> then decides allow or disallow. See
/// <see cref="Evaluation.RulesEvaluator.IsAllowed"/> for how a list of rules is combined.</para></summary>
public sealed record LaunchRule
{
    /// <summary>"allow" or "disallow". Anything other than "allow" is treated as a disallow.</summary>
    public required string Action { get; init; }

    /// <summary>OS restriction (optional): "linux", "windows", "osx", "osx-arm64", etc.</summary>
    public string? OsName { get; init; }

    /// <summary>OS version restriction (optional): a .NET regular expression matched against
    /// <see cref="Evaluation.EvaluationContext.OsVersion"/> — Mojang publishes patterns such as
    /// <c>^10\.</c> to gate Windows 10 natives. A malformed or pathological pattern is
    /// treated as non-matching rather than throwing, so bad remote metadata cannot break a launch.</summary>
    public string? OsVersion { get; init; }

    /// <summary>Architecture restriction (optional): "x86", "x64", "arm64".</summary>
    public string? OsArch { get; init; }

    /// <summary>Feature constraints (optional): the exact <c>features</c> map from the metadata,
    /// e.g. <c>{"is_demo_user": true}</c> or <c>{"has_custom_resolution": false}</c>.
    /// Every entry must hold for the rule to match: a key mapped to <c>true</c> requires the
    /// feature to be present in <see cref="Evaluation.EvaluationContext.Features"/>, a key mapped to
    /// <c>false</c> requires it to be absent. Null or empty = no feature constraint.</summary>
    public IReadOnlyDictionary<string, bool>? Features { get; init; }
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
