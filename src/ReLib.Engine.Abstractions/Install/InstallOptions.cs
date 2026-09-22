namespace ReLib.Engine.Abstractions.Install;

/// <summary>
/// Per-operation install knobs for the download pipeline. Passed per call —
/// the caller decides freshness. <see langword="null"/> (or ≤ 0) concurrency knobs
/// fall back to the installer's CPU heuristic; <c>DownloadRetryCount</c> is exact
/// (0 = no retries).
/// </summary>
public sealed record InstallOptions
{
    /// <summary>Max concurrent resolution/install tasks (checker block).
    /// Null or ≤ 0 = CPU heuristic.</summary>
    public int? MaxConcurrentTasks { get; init; }

    /// <summary>Max concurrent HTTP downloads (downloader block).
    /// Null or ≤ 0 = CPU heuristic.</summary>
    public int? MaxConcurrentDownloads { get; init; }

    /// <summary>Download retry count. Default 3; 0 = no retries.</summary>
    public int DownloadRetryCount { get; init; } = 3;
}
