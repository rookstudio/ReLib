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

    /// <summary>Maximum time a download may go without receiving a single byte before that
    /// attempt is treated as stalled and retried. <see cref="HttpClient.Timeout"/> stops at the
    /// response headers when the body is streamed, so without this a proxy or CDN that sends
    /// headers and then stops writing would hang the install forever. Default 60 seconds;
    /// zero or negative disables the read timeout.</summary>
    public TimeSpan DownloadReadTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Refuse the install when any entry carries no digest. Default <see langword="false"/>:
    /// ReLib can still download such an entry, but it cannot verify it, and a cached copy is trusted
    /// on size alone. A launcher that treats integrity as a promise should set this so a source that
    /// silently drops its digests fails the install instead of weakening it.</summary>
    public bool RequireFileHashes { get; init; }

    /// <summary>Path to the persisted verified-file cache (absolute, or relative to the process
    /// working directory). When set, a file already on disk is trusted from the cache on a matching
    /// digest, algorithm, size, and last-write time instead of being re-hashed on every install.
    /// A digest is still required to record an entry. Null lets the <c>InstallService</c> pipeline
    /// choose <c>&lt;gameDir&gt;/.relib/verified-files.json</c>; an empty string disables the cache
    /// there, and a direct <c>ParallelGameInstaller</c> call with null is cacheless.</summary>
    public string? VerificationCachePath { get; init; }

    /// <summary>Resume an interrupted download from its partial file on the next attempt (and the
    /// next install) using an HTTP range request. Default <see langword="true"/>. When disabled,
    /// every attempt starts from zero and the partial file is deleted on failure.</summary>
    public bool ResumeDownloads { get; init; } = true;

    /// <summary>Delay applied between retryable download attempts, multiplied by the attempt number
    /// that just failed. <see cref="TimeSpan.Zero"/> disables the delay. No delay is applied after
    /// the last attempt or when the caller cancels. Default 200 ms.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(200);
}
