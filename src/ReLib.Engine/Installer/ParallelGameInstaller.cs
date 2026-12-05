using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading.Tasks.Dataflow;
using Microsoft.Extensions.Logging;

namespace ReLib.Engine.Installer;

using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Installer.UpdateTasks;

/// <summary>Parallel download pipeline using TPL Dataflow.
/// Two-stage: checker (digest + file existence) → downloader (HTTP + verify + post-tasks).</summary>
internal sealed class ParallelGameInstaller : IGameInstaller
{
    private readonly HttpClient _http;
    private readonly int _maxChecker;
    private readonly int _maxDownloader;
    private readonly int _boundedCapacity;
    private readonly int _maxRetries;
    private readonly ILogger? _logger;

    /// <param name="http">HttpClient used for all downloads.</param>
    /// <param name="maxChecker">Checker-block concurrency; ≤0 uses a derived default.</param>
    /// <param name="maxDownloader">Downloader-block concurrency; ≤0 uses a derived default.</param>
    /// <param name="boundedCapacity">Bounded capacity of the download pipeline.</param>
    /// <param name="maxRetries">Retry count for failed downloads.</param>
    /// <param name="logger">Optional logger.</param>
    public ParallelGameInstaller(
        HttpClient http,
        int maxChecker = 0,
        int maxDownloader = 0,
        int boundedCapacity = 2048,
        int maxRetries = 3,
        ILogger<ParallelGameInstaller>? logger = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _logger = logger;

        if (maxChecker <= 0)
            maxChecker = Math.Max(1, Math.Min(4, Environment.ProcessorCount));
        if (maxDownloader <= 0)
            maxDownloader = Math.Max(4, Math.Min(8, Environment.ProcessorCount));

        _maxChecker = maxChecker;
        _maxDownloader = maxDownloader;
        _boundedCapacity = boundedCapacity;
        _maxRetries = maxRetries;
    }

    /// <summary>Effective checker-block concurrency.</summary>
    public int MaxChecker => _maxChecker;

    /// <summary>Effective downloader-block concurrency.</summary>
    public int MaxDownloader => _maxDownloader;

    /// <summary>Bounded capacity of the download pipeline.</summary>
    public int BoundedCapacity => _boundedCapacity;

    /// <summary>Install all files: check → download → verify → post-tasks, with progress.
    /// Per-call <paramref name="options"/> override the ctor defaults (0/absent = ctor values).</summary>
    public async Task InstallAsync(
        IEnumerable<GameFileEntry> files,
        InstallOptions? options = null,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default)
    {
        var allFiles = files.ToList();
        int totalFiles = allFiles.Count;
        if (totalFiles == 0)
        {
            _logger?.LogInformation("No files to install.");
            return;
        }

        var checker = options?.MaxConcurrentTasks ?? 0;
        if (checker <= 0)
            checker = _maxChecker;
        var downloader = options?.MaxConcurrentDownloads ?? 0;
        if (downloader <= 0)
            downloader = _maxDownloader;
        // DownloadRetryCount = 0 means "one attempt, no retries", not "zero attempts".
        var retries = Math.Max(1, options?.DownloadRetryCount ?? _maxRetries);

        _logger?.LogInformation("Installing {FileCount} files (checker={Checkers}, downloader={Downloaders}, retries={Retries})",
            totalFiles, checker, downloader, retries);

        // Entries without a digest are downloaded on trust: a corrupted local copy is not detected
        // as stale, so it is never repaired. Surface how many there are rather than staying silent.
        var unverifiable = allFiles.Count(f => string.IsNullOrEmpty(f.Hash));
        if (unverifiable > 0)
        {
            _logger?.LogDebug(
                "{Unverifiable} of {FileCount} files carry no digest; their integrity is not verified",
                unverifiable, totalFiles);
        }

        // Report queued for every file
        foreach (var f in allFiles)
            fileProgress?.Report(new FileProgress(totalFiles, 0, f.Name));

        var completedFiles = 0;
        // trackAllValues: the aggregate below reads .Values, which throws on a ThreadLocal
        // constructed without it. Every test run before this flag existed never passed
        // byteProgress, so the reading path was dead code — and a real caller with a byte
        // progress bar hit InvalidOperationException at install completion instead.
        using var progressStorage = new ThreadLocal<ByteProgress>(
            () => new ByteProgress(0, 0), trackAllValues: true);

        // Build pipeline: TransformBlock (checker) → ActionBlock (downloader)
        var checkBlock = new TransformBlock<GameFileEntry, (GameFileEntry, bool)>(
            file => Task.FromResult((file, NeedUpdate(file))),
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = checker,
                BoundedCapacity = _boundedCapacity,
                CancellationToken = ct,
            });

        var downloadBlock = new ActionBlock<(GameFileEntry, bool)>(
            async tuple =>
            {
                var (file, needUpdate) = tuple;

                if (needUpdate)
                    await DownloadFileAsync(file, progressStorage, retries, ct).ConfigureAwait(false);

                // Always run post-tasks (e.g. chmod even for cached files)
                await RunPostTasksAsync(file, ct).ConfigureAwait(false);

                // Report file progress on completion
                var done = Interlocked.Increment(ref completedFiles);
                fileProgress?.Report(new FileProgress(totalFiles, done, null));

                // Byte progress is aggregated on every file completion, not once after the
                // whole install: a byte-level progress bar would otherwise never move while
                // files are still downloading. The snapshot is cheap (one slot per worker
                // thread) and the total only ever grows.
                if (byteProgress != null && progressStorage.IsValueCreated)
                {
                    var aggregated = progressStorage.Values
                        .Where(p => p != null)
                        .Aggregate(new ByteProgress(0, 0), (acc, p) => acc + p!);
                    byteProgress.Report(aggregated);
                }
            },
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = downloader,
                BoundedCapacity = _boundedCapacity,
                CancellationToken = ct,
            });

        // Link checker → downloader
        checkBlock.LinkTo(downloadBlock, new DataflowLinkOptions { PropagateCompletion = true });

        // Feed all files into the checker
        foreach (var file in allFiles)
            await checkBlock.SendAsync(file, ct).ConfigureAwait(false);
        checkBlock.Complete();

        // Wait for all downloads to finish
        await downloadBlock.Completion.ConfigureAwait(false);

        _logger?.LogInformation("Installation complete: {CompletedFiles}/{TotalFiles} files",
            completedFiles, totalFiles);

        // No final byte report: every file completion above already reported the aggregate,
        // and an all-cached install has nothing byte-wise to report.
    }

    // Hash a stream with the algorithm the entry declares. Mojang publishes SHA-1 for everything,
    // but some meta sources publish only SHA-256 — hashing those with SHA-1 would never match.
    private static string ComputeDigest(Stream stream, FileHashAlgorithm algorithm)
    {
        var hash = algorithm == FileHashAlgorithm.Sha256
            ? SHA256.HashData(stream)
            : SHA1.HashData(stream);
        return Convert.ToHexStringLower(hash);
    }

    private static string AlgorithmName(FileHashAlgorithm algorithm) =>
        algorithm == FileHashAlgorithm.Sha256 ? "SHA-256" : "SHA-1";

    private static bool NeedUpdate(GameFileEntry file)
    {
        if (string.IsNullOrEmpty(file.Path))
            return false;
        if (!File.Exists(file.Path))
            return true;

        if (file.IsAlwaysStale)
            return true;

        if (string.IsNullOrEmpty(file.Hash))
            return false;

        try
        {
            using var stream = File.OpenRead(file.Path);
            return ComputeDigest(stream, file.HashAlgorithm) != file.Hash.ToLowerInvariant();
        }
        catch
        {
            return true;
        }
    }

    private async Task DownloadFileAsync(
        GameFileEntry file,
        ThreadLocal<ByteProgress> progressStorage,
        int maxRetries,
        CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(file.Path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // The expected size registers once per file, across retry attempts; chunks then add
        // only their delta. Registering (totalBytes, progressed) on every chunk multiplied
        // the total by the chunk count and re-counted every intermediate byte total — any
        // real file larger than the 80 KB buffer reported inflated numbers on both counters.
        var totalRegistered = false;
        var urls = new List<string>(1 + file.FallbackUrls.Count) { file.Url };
        urls.AddRange(file.FallbackUrls.Where(url => !string.IsNullOrWhiteSpace(url)));
        urls = urls.Distinct(StringComparer.Ordinal).ToList();

        for (int attempt = 1; attempt <= maxRetries; attempt++)
        {
            // A process-private temp name: two launchers installing the same shared library
            // must not truncate each other's in-flight file before the atomic move.
            var tempPath = file.Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var url = urls[(attempt - 1) % urls.Count];
                using var response = await _http.GetAsync(
                    url, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength ?? file.Size;

                if (totalBytes > 0 && !totalRegistered)
                {
                    var current = progressStorage.Value ?? new ByteProgress(0, 0);
                    progressStorage.Value = current + new ByteProgress(totalBytes, 0);
                    totalRegistered = true;
                }

                var contentStream = await response.Content.ReadAsStreamAsync(ct)
                    .ConfigureAwait(false);
                await using (contentStream.ConfigureAwait(false))
                {
                    using var fileStream = File.Create(tempPath);
                    if (totalBytes > 0)
                    {
                        var buffer = new byte[81920];
                        int bytesRead;
                        while ((bytesRead = await contentStream.ReadAsync(buffer, ct)
                            .ConfigureAwait(false)) > 0)
                        {
                            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct)
                                .ConfigureAwait(false);
                            var current = progressStorage.Value ?? new ByteProgress(0, 0);
                            progressStorage.Value = current + new ByteProgress(0, bytesRead);
                        }
                    }
                    else
                    {
                        await contentStream.CopyToAsync(fileStream, ct).ConfigureAwait(false);
                    }
                }

                // Integrity verification after download
                if (!string.IsNullOrEmpty(file.Hash))
                {
                    using var verifyStream = File.OpenRead(tempPath);
                    var hashString = ComputeDigest(verifyStream, file.HashAlgorithm);
                    if (hashString != file.Hash.ToLowerInvariant())
                    {
                        File.Delete(tempPath);
                        if (attempt < maxRetries) continue;
                        throw new InvalidDataException(
                            $"{AlgorithmName(file.HashAlgorithm)} mismatch for {file.Name}: " +
                            $"expected {file.Hash}, got {hashString}");
                    }
                }

                // Atomic rename — overwrite:true eliminates the TOCTOU race between
                // a File.Exists check + File.Delete and the subsequent File.Move.
                File.Move(tempPath, file.Path, overwrite: true);

                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (attempt < maxRetries)
            {
                _logger?.LogWarning(ex, "Download attempt {Attempt}/{MaxRetries} failed for {FileName}: {ErrorMessage}",
                    attempt, maxRetries, file.Name, ex.Message);
            }
            finally
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (IOException) { /* best effort */ }
                catch (UnauthorizedAccessException) { /* best effort */ }
            }
        }
    }

    private static async Task RunPostTasksAsync(GameFileEntry file, CancellationToken ct)
    {
        foreach (var task in file.PostTasks)
            await task.ExecuteAsync(file.Path, ct).ConfigureAwait(false);
    }
}
