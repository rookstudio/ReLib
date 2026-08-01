using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading.Tasks.Dataflow;
using Microsoft.Extensions.Logging;

namespace ReLib.Engine.Installer;

using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Installer.UpdateTasks;

/// <summary>Parallel download pipeline using TPL Dataflow.
/// Two-stage: checker (SHA-1 + file existence) → downloader (HTTP + verify + post-tasks).</summary>
public sealed class ParallelGameInstaller : IGameInstaller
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

    /// <summary>Install all files: check → download → verify → post-tasks, with progress.</summary>
    public async Task InstallAsync(
        IEnumerable<GameFileEntry> files,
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

        _logger?.LogInformation("Installing {FileCount} files (checker={Checkers}, downloader={Downloaders})",
            totalFiles, _maxChecker, _maxDownloader);

        // Report queued for every file
        foreach (var f in allFiles)
            fileProgress?.Report(new FileProgress(totalFiles, 0, f.Name));

        var completedFiles = 0;
        var progressStorage = new ThreadLocal<ByteProgress>(() => new ByteProgress(0, 0));

        // Build pipeline: TransformBlock (checker) → ActionBlock (downloader)
        var checkBlock = new TransformBlock<GameFileEntry, (GameFileEntry, bool)>(
            file => Task.FromResult((file, NeedUpdate(file))),
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = _maxChecker,
                BoundedCapacity = _boundedCapacity,
                CancellationToken = ct,
            });

        var downloadBlock = new ActionBlock<(GameFileEntry, bool)>(
            async tuple =>
            {
                var (file, needUpdate) = tuple;

                if (needUpdate)
                    await DownloadFileAsync(file, progressStorage, ct).ConfigureAwait(false);

                // Always run post-tasks (e.g. chmod even for cached files)
                await RunPostTasksAsync(file, ct).ConfigureAwait(false);

                // Report file progress on completion
                var done = Interlocked.Increment(ref completedFiles);
                fileProgress?.Report(new FileProgress(totalFiles, done, null));
            },
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = _maxDownloader,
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

        // Final byte progress report
        if (byteProgress != null && progressStorage.IsValueCreated)
        {
            var aggregated = progressStorage.Values
                .Where(p => p != null)
                .Aggregate(new ByteProgress(0, 0), (acc, p) => acc + p!);
            byteProgress.Report(aggregated);
        }
    }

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
            var hash = SHA1.HashData(stream);
            var hashString = Convert.ToHexString(hash).ToLowerInvariant();
            return hashString != file.Hash.ToLowerInvariant();
        }
        catch
        {
            return true;
        }
    }

    private async Task DownloadFileAsync(
        GameFileEntry file,
        ThreadLocal<ByteProgress> progressStorage,
        CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(file.Path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        for (int attempt = 1; attempt <= _maxRetries; attempt++)
        {
            try
            {
                using var response = await _http.GetAsync(
                    file.Url, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength ?? file.Size;
                var tempPath = file.Path + ".tmp";

                await using (var contentStream = await response.Content.ReadAsStreamAsync(ct)
                    .ConfigureAwait(false))
                await using (var fileStream = File.Create(tempPath))
                {
                    if (totalBytes > 0)
                    {
                        var buffer = new byte[81920];
                        long progressed = 0;
                        int bytesRead;
                        while ((bytesRead = await contentStream.ReadAsync(buffer, ct)
                            .ConfigureAwait(false)) > 0)
                        {
                            await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct)
                                .ConfigureAwait(false);
                            progressed += bytesRead;
                            var current = progressStorage.Value ?? new ByteProgress(0, 0);
                            progressStorage.Value = current + new ByteProgress(totalBytes, progressed);
                        }
                    }
                    else
                    {
                        await contentStream.CopyToAsync(fileStream, ct).ConfigureAwait(false);
                    }
                }

                // SHA-1 verification after download
                if (!string.IsNullOrEmpty(file.Hash))
                {
                    await using var verifyStream = File.OpenRead(tempPath);
                    var hash = SHA1.HashData(verifyStream);
                    var hashString = Convert.ToHexString(hash).ToLowerInvariant();
                    if (hashString != file.Hash.ToLowerInvariant())
                    {
                        File.Delete(tempPath);
                        if (attempt < _maxRetries) continue;
                        throw new InvalidDataException(
                            $"SHA-1 mismatch for {file.Name}: expected {file.Hash}, got {hashString}");
                    }
                }

                // Atomic rename — overwrite:true eliminates the TOCTOU race between
                // a File.Exists check + File.Delete and the subsequent File.Move.
                File.Move(tempPath, file.Path, overwrite: true);

                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (attempt < _maxRetries)
            {
                _logger?.LogWarning(ex, "Download attempt {Attempt}/{MaxRetries} failed for {FileName}: {ErrorMessage}",
                    attempt, _maxRetries, file.Name, ex.Message);
            }
        }
    }

    private static async Task RunPostTasksAsync(GameFileEntry file, CancellationToken ct)
    {
        foreach (var task in file.PostTasks)
            await task.ExecuteAsync(file.Path, ct).ConfigureAwait(false);
    }
}
