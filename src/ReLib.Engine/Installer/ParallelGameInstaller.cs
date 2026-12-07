using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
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
    private const double MaxRetryDelayMilliseconds = 5_000;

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
        var readTimeout = options?.DownloadReadTimeout ?? TimeSpan.FromSeconds(60);
        var resumeDownloads = options?.ResumeDownloads ?? true;
        var retryDelay = options?.RetryDelay ?? TimeSpan.FromMilliseconds(200);

        _logger?.LogInformation("Installing {FileCount} files (checker={Checkers}, downloader={Downloaders}, retries={Retries})",
            totalFiles, checker, downloader, retries);

        // Entries without a digest are downloaded on trust: a corrupted local copy is not detected
        // as stale, so it is never repaired. Surface every such entry rather than staying silent,
        // and let a caller that treats integrity as a promise refuse the install outright.
        var unverifiable = allFiles.Where(f => string.IsNullOrEmpty(f.Hash)).ToList();
        if (unverifiable.Count > 0)
        {
            if (options?.RequireFileHashes == true)
            {
                throw new InvalidDataException(
                    $"Install refused: {unverifiable.Count} of {totalFiles} files carry no digest " +
                    $"(first: '{unverifiable[0].Name}'). RequireFileHashes is set, so an unverified " +
                    "download is not acceptable.");
            }

            _logger?.LogWarning(
                "{Unverifiable} of {FileCount} files carry no digest; their integrity is not verified",
                unverifiable.Count, totalFiles);
        }

        // Report queued for every file
        foreach (var f in allFiles)
            fileProgress?.Report(new FileProgress(totalFiles, 0, f.Name));

        // Declared at method scope: the using disposes (flushes) after the pipeline, even a
        // faulted one. A cache that cannot be written is logged and ignored by Flush itself.
        var cachePath = options?.VerificationCachePath;
        using var cache = string.IsNullOrEmpty(cachePath)
            ? null
            : VerifiedFileCache.TryCreate(cachePath, _logger);

        var completedFiles = 0;
        var tracker = byteProgress == null ? null : new ByteProgressTracker(byteProgress);

        // Build pipeline: TransformBlock (checker) → ActionBlock (downloader)
        var checkBlock = new TransformBlock<GameFileEntry, (GameFileEntry, bool)>(
            file => Task.FromResult((file, NeedUpdate(file, cache))),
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
                    await DownloadFileAsync(
                        file, tracker, retries, readTimeout, resumeDownloads, retryDelay, cache, ct)
                        .ConfigureAwait(false);

                // Always run post-tasks (e.g. chmod even for cached files)
                await RunPostTasksAsync(file, ct).ConfigureAwait(false);

                // Report file progress on completion
                var done = Interlocked.Increment(ref completedFiles);
                fileProgress?.Report(new FileProgress(totalFiles, done, null));
            },
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = downloader,
                BoundedCapacity = _boundedCapacity,
                CancellationToken = ct,
            });

        // Link checker → downloader
        checkBlock.LinkTo(downloadBlock, new DataflowLinkOptions { PropagateCompletion = true });

        // Feeding is the one place a bounded pipeline can deadlock: once the downloader stops
        // consuming (fault, cancellation), a SendAsync waiting for capacity never returns. The
        // completion continuation cancels the feed, and the await below then surfaces the
        // downloader's original exception instead of hanging the install.
        using var feedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var stopFeed = downloadBlock.Completion.ContinueWith(
            static (_, state) =>
            {
                try { ((CancellationTokenSource)state!).Cancel(); }
                catch (ObjectDisposedException) { /* install already returned */ }
            },
            feedCts,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

        Exception? feedFailure = null;
        try
        {
            foreach (var file in allFiles)
            {
                if (!await checkBlock.SendAsync(file, feedCts.Token).ConfigureAwait(false))
                    break;
            }
            checkBlock.Complete();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The downloader completed or faulted first; its exception below is the real one.
        }
        catch (Exception ex)
        {
            feedFailure = ex;
            checkBlock.Complete();
        }

        try
        {
            await downloadBlock.Completion.ConfigureAwait(false);
        }
        catch (Exception) when (feedFailure != null)
        {
            // A feed failure preceded a downstream one; surface the cause, not its consequence.
            throw feedFailure;
        }

        if (feedFailure != null)
            throw feedFailure;

        _logger?.LogInformation("Installation complete: {CompletedFiles}/{TotalFiles} files",
            completedFiles, totalFiles);

        // A final snapshot makes "all downloads finished" observable even when the last completed
        // file raced another worker's report. Cached-only installs have no byte progress to report.
        tracker?.ReportFinal();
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

    private static bool NeedUpdate(GameFileEntry file, VerifiedFileCache? cache)
    {
        if (string.IsNullOrWhiteSpace(file.Path))
            throw new InvalidOperationException(
                $"File '{file.Name}' has no destination path; install entries must be absolute targets.");

        if (!File.Exists(file.Path))
            return true;

        if (file.IsAlwaysStale)
            return true;

        var info = new FileInfo(file.Path);

        if (string.IsNullOrEmpty(file.Hash))
        {
            // No digest means the cache cannot be verified. The declared size is still a real
            // signal: a truncated or different file is stale and is repaired, instead of being
            // trusted forever just because its path exists.
            return file.Size > 0 && info.Length != file.Size;
        }

        // Trust factors (path, digest, algorithm, exact size, last-write time) all still match:
        // the file is the one that was verified last time, so it is not opened or re-hashed.
        // Property reads live inside the try: the file can disappear between File.Exists and here,
        // and a vanished file is simply stale (re-downloaded), not an install failure.
        try
        {
            var size = info.Length;
            var lastWriteUtc = info.LastWriteTimeUtc;
            if (cache is not null
                && cache.IsVerified(file.Path, file.Hash, file.HashAlgorithm, size, lastWriteUtc))
            {
                return false;
            }

            using var stream = File.OpenRead(file.Path);
            if (!string.Equals(
                    ComputeDigest(stream, file.HashAlgorithm), file.Hash,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            cache?.MarkVerified(file.Path, file.Hash, file.HashAlgorithm, size, lastWriteUtc);
            return false;
        }
        catch
        {
            return true;
        }
    }

    private async Task DownloadFileAsync(
        GameFileEntry file,
        ByteProgressTracker? tracker,
        int maxRetries,
        TimeSpan readTimeout,
        bool resumeDownloads,
        TimeSpan retryDelay,
        VerifiedFileCache? cache,
        CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(file.Path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var urls = new List<string>(1 + file.FallbackUrls.Count) { file.Url };
        urls.AddRange(file.FallbackUrls.Where(url => !string.IsNullOrWhiteSpace(url)));
        urls = urls.Distinct(StringComparer.Ordinal).ToList();

        // A stable partial path (not a per-attempt GUID) so a failed attempt — or a whole process
        // — resumes instead of starting over. The digest prefix keeps two different artifacts
        // sharing one target from appending to each other's bytes.
        var partialPath = file.Path + "." +
            (string.IsNullOrEmpty(file.Hash)
                ? ""
                : file.Hash[..Math.Min(12, file.Hash.Length)].ToLowerInvariant()) +
            ".relib-part";

        // One transfer owns this file across every retry. A failed attempt's bytes are reset
        // before the next attempt, so retries cannot inflate the aggregate (the old ThreadLocal
        // progress kept every partial attempt forever). The declared total only ever grows, and
        // completion moves the final byte count out of the active set exactly once.
        var transfer = tracker?.Begin();
        var completed = false;
        try
        {
            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                transfer?.ResetAttempt();

                // How many bytes an earlier attempt left behind. A partial that already exceeds
                // the declared size is not a resumable prefix: discard it and start from zero.
                long resumeFrom = 0;
                if (File.Exists(partialPath))
                {
                    var partialLength = new FileInfo(partialPath).Length;
                    if (!resumeDownloads || (file.Size > 0 && partialLength > file.Size))
                        TryDelete(partialPath);
                    else
                        resumeFrom = partialLength;
                }

                // One timer per attempt: it starts at the request, is reset before every read,
                // and only fires after a full read timeout without a received byte. A separate
                // total-transfer deadline would abort a large but healthy download.
#pragma warning disable CA2000 // using declaration is disposed on the retry `continue`; analyzer misses it
                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
#pragma warning restore CA2000
                var attemptToken = attemptCts.Token;
                try
                {
                    var url = urls[(attempt - 1) % urls.Count];
                    HttpResponseMessage? response = null;
                    try
                    {
                        using var request = new HttpRequestMessage(HttpMethod.Get, url);
                        if (resumeFrom > 0)
                            request.Headers.Range = new RangeHeaderValue(resumeFrom, null);

                        if (readTimeout > TimeSpan.Zero)
                            attemptCts.CancelAfter(readTimeout);
                        response = await _http.SendAsync(
                            request, HttpCompletionOption.ResponseHeadersRead, attemptToken)
                            .ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new TimeoutException(
                            $"Download of {file.Name} failed to return response headers within " +
                            $"{readTimeout.TotalSeconds:0}s");
                    }

                    using (response)
                    {
                        // A partial the server cannot satisfy is unusable; the next attempt asks
                        // for the whole body from zero.
                        if (resumeFrom > 0 && response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
                        {
                            TryDelete(partialPath);
                            throw new IOException(
                                $"{file.Name}: the server refused to resume at byte {resumeFrom}; " +
                                "restarting from zero");
                        }

                        response.EnsureSuccessStatusCode();

                        var append = false;
                        if (resumeFrom > 0 && response.StatusCode == HttpStatusCode.PartialContent)
                        {
                            var contentRange = response.Content.Headers.ContentRange;
                            if (contentRange?.From != resumeFrom)
                            {
                                TryDelete(partialPath);
                                throw new IOException(
                                    $"{file.Name}: the server answered with an unexpected " +
                                    $"Content-Range ({contentRange}) for a resume at byte {resumeFrom}");
                            }

                            append = true;
                        }
                        else
                        {
                            // A full body (a 200 to a range request, or any non-range response)
                            // replaces whatever the partial holds.
                            resumeFrom = 0;
                        }

                        var contentLength = response.Content.Headers.ContentLength ?? 0;
                        // The declared size is authoritative; Content-Length only fills the unknown-size case,
                        // because a proxy may report a compressed length while the body is decoded.
                        transfer?.RegisterTotal(file.Size > 0 ? file.Size : resumeFrom + contentLength);

                        var contentStream = await response.Content.ReadAsStreamAsync(attemptToken)
                            .ConfigureAwait(false);
                        await using (contentStream.ConfigureAwait(false))
                        {
                            // FileShare.None makes the partial exclusive: a second download of the
                            // same target fails its write as an ordinary IOException and retries.
                            using var fileStream = append
                                ? new FileStream(
                                    partialPath, FileMode.Append, FileAccess.Write, FileShare.None)
                                : new FileStream(
                                    partialPath, FileMode.Create, FileAccess.Write, FileShare.None);
                            if (append && fileStream.Length != resumeFrom)
                            {
                                throw new IOException(
                                    $"{file.Name}: the partial file changed while resuming " +
                                    $"(expected {resumeFrom} bytes, found {fileStream.Length})");
                            }

                            var buffer = new byte[81920];
                            long written = resumeFrom;
                            while (true)
                            {
                                if (readTimeout > TimeSpan.Zero)
                                    attemptCts.CancelAfter(readTimeout);

                                int bytesRead;
                                try
                                {
                                    bytesRead = await contentStream.ReadAsync(buffer, attemptToken)
                                        .ConfigureAwait(false);
                                }
                                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                                {
                                    throw new TimeoutException(
                                        $"Download of {file.Name} received no data for " +
                                        $"{readTimeout.TotalSeconds:0}s");
                                }

                                if (bytesRead == 0)
                                    break;

                                await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct)
                                    .ConfigureAwait(false);
                                written += bytesRead;
                                transfer?.Add(bytesRead);
                            }

                            // The publisher declared an exact size; a body of another length is not
                            // the artifact, even when no digest was published. Hashing alone cannot
                            // catch this for hash-less entries.
                            if (file.Size > 0 && written != file.Size)
                            {
                                throw new InvalidDataException(
                                    $"Size mismatch for {file.Name}: expected {file.Size} bytes, " +
                                    $"received {written}");
                            }
                        }

                        // Integrity verification after download
                        if (!string.IsNullOrEmpty(file.Hash))
                        {
                            using var verifyStream = File.OpenRead(partialPath);
                            var hashString = ComputeDigest(verifyStream, file.HashAlgorithm);
                            if (!string.Equals(hashString, file.Hash, StringComparison.OrdinalIgnoreCase))
                            {
                                TryDelete(partialPath);
                                if (attempt < maxRetries) continue;
                                throw new InvalidDataException(
                                    $"{AlgorithmName(file.HashAlgorithm)} mismatch for {file.Name}: " +
                                    $"expected {file.Hash}, got {hashString}");
                            }
                        }

                        // Atomic rename — overwrite:true eliminates the TOCTOU race between
                        // a File.Exists check + File.Delete and the subsequent File.Move.
                        File.Move(partialPath, file.Path, overwrite: true);
                        transfer?.Complete(new FileInfo(file.Path).Length);
                        MarkVerified(cache, file);
                        completed = true;
                        return;
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex) when (attempt < maxRetries)
                {
                    // Remove this attempt's partial bytes from the live aggregate before retrying;
                    // otherwise a failed download stays there and the progress bar never recovers.
                    transfer?.ResetAttempt();
                    _logger?.LogWarning(ex, "Download attempt {Attempt}/{MaxRetries} failed for {FileName}: {ErrorMessage}",
                        attempt, maxRetries, file.Name, ex.Message);

                    // Linear backoff between retryable attempts, scaled by the attempt that failed
                    // and capped so a large retry count cannot produce an absurd sleep. Zero
                    // disables it, and the last attempt never reaches this block.
                    if (retryDelay > TimeSpan.Zero)
                    {
                        var delayMilliseconds = Math.Min(
                            retryDelay.TotalMilliseconds * attempt, MaxRetryDelayMilliseconds);
                        await Task.Delay(
                            TimeSpan.FromMilliseconds(delayMilliseconds), ct).ConfigureAwait(false);
                    }
                }
            }
        }
        finally
        {
            if (!completed)
            {
                transfer?.Abort();
                // A resumed partial is kept for the next attempt/install; without resume it is
                // an orphan and is removed here.
                if (!resumeDownloads)
                    TryDelete(partialPath);
            }
        }
    }

    private static void MarkVerified(VerifiedFileCache? cache, GameFileEntry file)
    {
        if (cache is null || string.IsNullOrEmpty(file.Hash))
            return;

        var info = new FileInfo(file.Path);
        cache.MarkVerified(file.Path, file.Hash, file.HashAlgorithm, info.Length, info.LastWriteTimeUtc);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }

    /// <summary>Aggregates byte progress across parallel downloads without per-thread storage.
    /// Active attempts and completed files are separate counters, so a retry can discard its
    /// attempt's bytes without rewinding a completed file's contribution.</summary>
    private sealed class ByteProgressTracker
    {
        private readonly IProgress<ByteProgress> _sink;
        private readonly ConcurrentDictionary<long, Transfer> _active = new();
        private long _nextId;
        private long _total;
        private long _completed;
        // Incremented by every Add and decremented when a transfer leaves _active. A report must
        // not add _completed to a scan of _active: ConcurrentDictionary enumeration can still
        // yield an entry removed during the scan, which counted a just-completed file twice and
        // produced a progressed total above the declared one.
        private long _activeBytes;

        public ByteProgressTracker(IProgress<ByteProgress> sink) => _sink = sink;

        public Transfer Begin()
        {
            var transfer = new Transfer(this, Interlocked.Increment(ref _nextId));
            _active[transfer.Id] = transfer;
            return transfer;
        }

        public void RegisterTotal(Transfer transfer, long bytes)
        {
            if (bytes <= 0)
                return;

            var previous = Interlocked.Read(ref transfer.RegisteredTotal);
            if (bytes <= previous)
                return;

            Interlocked.Exchange(ref transfer.RegisteredTotal, bytes);
            Interlocked.Add(ref _total, bytes - previous);
            Report();
        }

        public void Complete(Transfer transfer, long bytes)
        {
            if (_active.TryRemove(transfer.Id, out _))
                Interlocked.Add(ref _activeBytes, -transfer.ReadBytes());
            Interlocked.Add(ref _completed, bytes);
            Report();
        }

        public void Abort(Transfer transfer)
        {
            if (_active.TryRemove(transfer.Id, out _))
            {
                Interlocked.Add(ref _activeBytes, -transfer.ReadBytes());
                Report();
            }
        }

        public void ReportFinal() => Report();

        private void Report()
        {
            // Read completed before active: Complete subtracts from active before adding to
            // completed, so this order can only undercount transiently, never duplicated bytes.
            var progressed = Interlocked.Read(ref _completed) + Interlocked.Read(ref _activeBytes);
            var total = Math.Max(Interlocked.Read(ref _total), progressed);
            _sink.Report(new ByteProgress(total, progressed));
        }

        internal sealed class Transfer(ByteProgressTracker owner, long id)
        {
            internal long Id { get; } = id;
            internal long RegisteredTotal;
            private long _bytes;

            internal long ReadBytes() => Interlocked.Read(ref _bytes);

            public void ResetAttempt()
            {
                var previous = Interlocked.Exchange(ref _bytes, 0);
                if (previous != 0)
                    Interlocked.Add(ref owner._activeBytes, -previous);
                owner.Report();
            }

            public void RegisterTotal(long bytes) => owner.RegisterTotal(this, bytes);

            public void Add(long bytes)
            {
                if (bytes <= 0)
                    return;
                Interlocked.Add(ref _bytes, bytes);
                Interlocked.Add(ref owner._activeBytes, bytes);
                owner.Report();
            }

            public void Complete(long bytes) => owner.Complete(this, bytes);

            public void Abort() => owner.Abort(this);
        }
    }

    private static async Task RunPostTasksAsync(GameFileEntry file, CancellationToken ct)
    {
        foreach (var task in file.PostTasks)
            await task.ExecuteAsync(file.Path, ct).ConfigureAwait(false);
    }
}
