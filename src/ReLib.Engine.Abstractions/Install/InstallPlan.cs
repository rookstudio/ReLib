using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Abstractions.Install;

/// <summary>A pure, transcribable description of everything a resolved profile needs installed —
/// the counterpart to <see cref="GameFileEntry"/> for a caller that materialises files through its
/// own effect system rather than letting ReLib write them. Every path is relative to the game
/// directory, so the caller roots them wherever it likes. Produced by
/// <see cref="IGameFileExtractor.DescribeInstallAsync"/>.
///
/// <para>Java runtime files are deliberately absent: a runtime is described separately by
/// <see cref="Java.JavaRuntimePlan"/>, so a caller that manages its own Java installation is not
/// handed a second, overlapping source of truth.</para></summary>
public sealed record InstallPlan
{
    /// <summary>Every downloadable file: launch libraries, installer libraries, module-path
    /// libraries, the native classifier jars, the asset index JSON, the asset objects, and the
    /// client jar. One entry per distinct target; alternate repositories ride on
    /// <see cref="InstallFile.FallbackUrls"/>.</summary>
    public required IReadOnlyList<InstallFile> Files { get; init; }

    /// <summary>The native classifier jars whose contents must be extracted into the natives
    /// directory. Each also appears in <see cref="Files"/> as a download; this list is the separate
    /// instruction to unpack it.</summary>
    public required IReadOnlyList<NativeLibrarySource> Natives { get; init; }

    /// <summary>The legacy asset materialisation for a pre-1.8 layout, or null for the modern
    /// hash-based layout (which needs none).</summary>
    public LegacyAssetMaterialization? LegacyAssets { get; init; }

    /// <summary>The official installer processing plan for upstream Forge/NeoForge 1.13+, or null
    /// when the profile has no installer. A caller that transcribes <see cref="Files"/> itself must
    /// also execute this plan before launching; ReLib's install path does both. Processor JARs are
    /// included in <see cref="Files"/>, so the plan can be built before any of them is downloaded.</summary>
    public InstallerProcessingPlan? Installer { get; init; }
}

/// <summary>One file to fetch and place, relative to the game directory.</summary>
public sealed record InstallFile
{
    /// <summary>A human-readable name for diagnostics — the library's Maven coordinate, the client
    /// jar's file name, or the asset key — mirroring <see cref="GameFileEntry.Name"/>. Not a path:
    /// a caller uses it to name a file in a refusal or a log, where a relative path reads poorly.</summary>
    public required string Name { get; init; }

    /// <summary>Target path relative to the game directory, using forward slashes
    /// (e.g. <c>libraries/net/…/x.jar</c>, <c>assets/objects/ab/abcd…</c>, <c>1.20.1.jar</c>).</summary>
    public required string RelativePath { get; init; }

    /// <summary>Absolute download URL.</summary>
    public required string Url { get; init; }

    /// <summary>Alternate absolute URLs for the same target, tried after <see cref="Url"/>.</summary>
    public IReadOnlyList<string> FallbackUrls { get; init; } = [];

    /// <summary>Lowercase hex digest in <see cref="DigestAlgorithm"/>, or null when the publisher
    /// declared none — a caller that requires a verifiable promise must decide how to treat that
    /// rather than have the decision made for it here.</summary>
    public string? Digest { get; init; }

    /// <summary>Algorithm <see cref="Digest"/> is expressed in.</summary>
    public FileHashAlgorithm DigestAlgorithm { get; init; }

    /// <summary>Exact size in bytes, or null when unknown.</summary>
    public long? Size { get; init; }

    /// <summary>Whether the file should always be re-fetched rather than trusted from a cache
    /// (a non-standard <c>@ext</c> Maven artifact whose content can change under a fixed name).</summary>
    public bool IsAlwaysStale { get; init; }

    /// <summary>Unix mode to apply after materialisation, or null for the default. Set only where
    /// ReLib marks a file executable.</summary>
    public int? UnixMode { get; init; }
}

/// <summary>A native classifier jar to unpack into the natives directory.</summary>
public sealed record NativeLibrarySource
{
    /// <summary>The classifier jar's path relative to the game directory — the same file that
    /// appears in <see cref="InstallPlan.Files"/> as a download.</summary>
    public required string RelativePath { get; init; }

    /// <summary>Lowercase hex digest, or null when the publisher declared none for the classifier.</summary>
    public string? Digest { get; init; }

    /// <summary>Algorithm <see cref="Digest"/> is expressed in.</summary>
    public FileHashAlgorithm DigestAlgorithm { get; init; }

    /// <summary>Archive entry names to skip during extraction (e.g. <c>META-INF/…</c>).</summary>
    public required IReadOnlyList<string> ExtractExcludes { get; init; }
}

/// <summary>How to materialise the asset objects under their original names for a pre-1.8 layout.</summary>
public sealed record LegacyAssetMaterialization
{
    /// <summary>The layout that requires materialisation (<see cref="AssetLayout.Virtual"/> or
    /// <see cref="AssetLayout.MapToResources"/>).</summary>
    public required AssetLayout Layout { get; init; }

    /// <summary>Where the named copies go, relative to the game directory
    /// (<c>assets/virtual/&lt;id&gt;</c> for virtual, <c>resources</c> for map-to-resources). This
    /// is also the directory a launch must pass as <c>--assetsDir</c> for these versions.</summary>
    public required string DestinationRelativePath { get; init; }

    /// <summary>Each asset object to copy: its content hash (source at
    /// <c>assets/objects/&lt;hash[..2]&gt;/&lt;hash&gt;</c>) and the original name it takes under the
    /// destination.</summary>
    public required IReadOnlyList<LegacyAssetObject> Objects { get; init; }
}

/// <summary>One legacy asset object: content hash plus the original name it is materialised under.</summary>
public sealed record LegacyAssetObject
{
    /// <summary>SHA-1 content hash; the source lives at <c>assets/objects/&lt;hash[..2]&gt;/&lt;hash&gt;</c>.</summary>
    public required string ObjectHash { get; init; }

    /// <summary>The object's original name/path relative to the destination directory.</summary>
    public required string Name { get; init; }

    /// <summary>Exact size in bytes the index publishes for the object, so a caller can bound the
    /// fetch that places it under its name.</summary>
    public long Size { get; init; }
}
