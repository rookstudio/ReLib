namespace ReLib.Engine.Abstractions.Install;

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

    /// <summary>Expected SHA-1 hex digest. Null = skip integrity verification.</summary>
    public string? Hash { get; init; }

    /// <summary>Expected file size in bytes. 0 = unknown.</summary>
    public long Size { get; init; }

    /// <summary>Post-download tasks (e.g. chmod, extraction).</summary>
    public IReadOnlyList<IUpdateTask> PostTasks { get; init; } = [];

    /// <summary>Always re-download, skip cache check.</summary>
    public bool IsAlwaysStale { get; init; }
}
