namespace ReLib.Engine.Abstractions.Install;

/// <summary>Digest algorithm a <see cref="GameFileEntry.Hash"/> is expressed in.</summary>
public enum FileHashAlgorithm
{
    /// <summary>SHA-1 — what Mojang's piston manifests publish for every artifact.</summary>
    Sha1 = 0,

    /// <summary>SHA-256 — published by some meta sources instead of, or alongside, SHA-1.</summary>
    Sha256 = 1,
}

/// <summary>A downloadable file in the install pipeline.
/// Immutable record — created by extractors, consumed by IGameInstaller.</summary>
public sealed record GameFileEntry
{
    /// <summary>Human-readable name (e.g. library Maven coordinate, asset hash, client.jar).</summary>
    public required string Name { get; init; }

    /// <summary>Absolute local filesystem path where the file should be saved.</summary>
    public required string Path { get; init; }

    /// <summary>Download URL. Must be absolute.</summary>
    public required string Url { get; init; }

    /// <summary>Alternate absolute URLs for the same bytes, tried on retry when the primary
    /// fails. Empty when the publisher named only one source.</summary>
    public IReadOnlyList<string> FallbackUrls { get; init; } = [];

    /// <summary>Expected hex digest, in the algorithm named by <see cref="HashAlgorithm"/>.
    /// Null = skip integrity verification.</summary>
    public string? Hash { get; init; }

    /// <summary>Algorithm <see cref="Hash"/> is expressed in. Defaults to SHA-1, which is what
    /// Mojang publishes. An entry whose only digest is a SHA-256 must say so — otherwise the
    /// installer compares a SHA-1 it computed against a 64-character digest, never matches, and
    /// re-downloads the file on every launch before finally failing verification.</summary>
    public FileHashAlgorithm HashAlgorithm { get; init; }

    /// <summary>Expected file size in bytes. 0 = unknown.</summary>
    public long Size { get; init; }

    /// <summary>Post-download tasks (e.g. chmod, extraction).</summary>
    public IReadOnlyList<IUpdateTask> PostTasks { get; init; } = [];

    /// <summary>Always re-download, skip cache check.</summary>
    public bool IsAlwaysStale { get; init; }
}
