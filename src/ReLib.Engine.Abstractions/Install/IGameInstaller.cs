namespace ReLib.Engine.Abstractions.Install;

/// <summary>Unified download pipeline. Installs a batch of GameFileEntry items with
/// SHA-1 cache verification, parallel concurrency, and dual progress reporting.</summary>
public interface IGameInstaller
{
    /// <summary>Download (or verify cached) all files, reporting progress.</summary>
    /// <param name="files">Files to install. Already-cached files are skipped.</param>
    /// <param name="options">Per-call install knobs (concurrency, retries); null = defaults.</param>
    /// <param name="fileProgress">Receives <c>FileProgress</c> on queue and completion.</param>
    /// <param name="byteProgress">Receives aggregated <c>ByteProgress</c> from downloads.</param>
    /// <param name="ct">Cancellation token.</param>
    Task InstallAsync(
        IEnumerable<GameFileEntry> files,
        InstallOptions? options = null,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default);
}
