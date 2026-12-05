using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using FluentAssertions;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Installer;

namespace ReLib.Engine.Tests;

/// <summary>Per-call InstallOptions behavior of the download pipeline: concurrency limits
/// actually bound the downloader block, and the retry count is honored per call.</summary>
public sealed class ParallelGameInstallerTests
{
    private sealed class TrackingHandler : HttpMessageHandler
    {
        private readonly byte[] _payload;
        private readonly TimeSpan _delay;
        private readonly int _failFirstRequests;
        private int _inFlight;
        private int _requests;
        private int _maxInFlight;

        public int MaxConcurrentInFlight => Volatile.Read(ref _maxInFlight);
        public int RequestCount => Volatile.Read(ref _requests);

        public TrackingHandler(byte[] payload, TimeSpan delay, int failFirstRequests = 0)
        {
            _payload = payload;
            _delay = delay;
            _failFirstRequests = failFirstRequests;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            var now = Interlocked.Increment(ref _inFlight);
            // Track the high-water mark of concurrent in-flight requests.
            while (true)
            {
                var max = Volatile.Read(ref _maxInFlight);
                if (now <= max || Interlocked.CompareExchange(ref _maxInFlight, now, max) == max)
                    break;
            }

            try
            {
                if (Volatile.Read(ref _requests) <= _failFirstRequests)
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError);

                if (_delay > TimeSpan.Zero)
                    await Task.Delay(_delay, cancellationToken).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(_payload),
                };
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }
    }

    private static (string Dir, string Hash) MakeFixture(byte[] payload)
    {
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        var hash = Convert.ToHexString(SHA1.HashData(payload)).ToLowerInvariant();
        return (dir, hash);
    }

    private static GameFileEntry MakeFile(string dir, string hash, byte[] payload, int index) => new()
    {
        Name = $"file{index}.jar",
        Path = Path.Combine(dir, $"file{index}.jar"),
        Url = $"http://localhost/file{index}.jar",
        Size = payload.Length,
        Hash = hash,
    };

    [Fact]
    public async Task ByteProgress_ReportsDuringInstall_EveryFileCompletion()
    {
        // Larger than the installer's 80 KB read buffer, so the download spans several
        // chunks — exactly the case where per-chunk accumulation used to inflate both
        // counters of ByteProgress.
        var payload = new byte[200_000];
        var (dir, hash) = MakeFixture(payload);
        using var handler = new TrackingHandler(payload, TimeSpan.Zero);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        var files = Enumerable.Range(0, 6).Select(i => MakeFile(dir, hash, payload, i)).ToList();
        // A plain synchronous collector, not Progress<T>: Progress<T> posts callbacks through
        // a SynchronizationContext, so reports can still sit in the queue when InstallAsync
        // returns — the count would then be flaky. The installer's contract is the Report
        // calls themselves, which this captures exactly.
        var byteReports = new ConcurrentQueue<ByteProgress>();
        var collector = new SynchronousProgress<ByteProgress>(byteReports.Enqueue);

        try
        {
            await installer.InstallAsync(
                files,
                options: null,
                byteProgress: collector);

            // One report per completed file: a byte-level progress bar must move while
            // files are still downloading, not only after the whole install finishes.
            byteReports.Count.Should().Be(files.Count);
            var total = (long)payload.Length * files.Count;
            // Snapshots are taken on parallel workers, so arrival order is not a contract.
            // At least one snapshot has seen every chunk land; several can, since a
            // completion racing the last chunk of another file snapshots after it. Totals
            // register when a file starts, so several snapshots carry the full total early;
            // nothing may overshoot either counter.
            byteReports.Select(r => r.ProgressedBytes).Max().Should().Be(total);
            byteReports.Select(r => r.TotalBytes).Max().Should().Be(total);
            byteReports.All(r => r.TotalBytes <= total && r.ProgressedBytes <= r.TotalBytes)
                .Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class SynchronousProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    [Fact]
    public async Task MaxConcurrentDownloads_LimitsDownloaderConcurrency()
    {
        var payload = new byte[4096];
        var (dir, hash) = MakeFixture(payload);
        using var handler = new TrackingHandler(payload, TimeSpan.FromMilliseconds(300));
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        var files = Enumerable.Range(0, 10).Select(i => MakeFile(dir, hash, payload, i)).ToList();

        try
        {
            await installer.InstallAsync(files, new InstallOptions { MaxConcurrentDownloads = 2 });

            handler.MaxConcurrentInFlight.Should().Be(2);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadRetryCount_Two_RetriesFailedDownload()
    {
        var payload = new byte[2048];
        var (dir, hash) = MakeFixture(payload);
        using var handler = new TrackingHandler(payload, TimeSpan.Zero, failFirstRequests: 1);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        try
        {
            await installer.InstallAsync([MakeFile(dir, hash, payload, 0)],
                new InstallOptions { DownloadRetryCount = 2 });

            // First attempt failed (500) and was retried exactly once.
            handler.RequestCount.Should().Be(2);
            File.Exists(Path.Combine(dir, "file0.jar")).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadRetryCount_Zero_MeansOneAttempt()
    {
        var payload = new byte[1024];
        var (dir, hash) = MakeFixture(payload);
        using var handler = new TrackingHandler(payload, TimeSpan.Zero, failFirstRequests: int.MaxValue);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        try
        {
            var act = () => installer.InstallAsync([MakeFile(dir, hash, payload, 0)],
                new InstallOptions { DownloadRetryCount = 0 });

            await act.Should().ThrowAsync<HttpRequestException>();
            handler.RequestCount.Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task FallbackUrl_IsUsedWhenPrimaryFails()
    {
        var payload = new byte[2048];
        var (dir, hash) = MakeFixture(payload);
        using var handler = new TrackingHandler(payload, TimeSpan.Zero, failFirstRequests: 1);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);
        var file = MakeFile(dir, hash, payload, 0) with
        {
            FallbackUrls = ["http://localhost/mirror/file0.jar"],
        };

        try
        {
            await installer.InstallAsync([file],
                new InstallOptions { DownloadRetryCount = 2 });

            handler.RequestCount.Should().Be(2);
            File.Exists(file.Path).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadRetryCount_One_DoesNotRetry()
    {
        var payload = new byte[1024];
        var (dir, hash) = MakeFixture(payload);
        using var handler = new TrackingHandler(payload, TimeSpan.Zero, failFirstRequests: int.MaxValue);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        try
        {
            var act = () => installer.InstallAsync([MakeFile(dir, hash, payload, 0)],
                new InstallOptions { DownloadRetryCount = 1 });

            await act.Should().ThrowAsync<HttpRequestException>();
            handler.RequestCount.Should().Be(1);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    // ===== Digest algorithm dispatch =====
    //
    // The pipeline used to hash every download with SHA-1 regardless of which digest the metadata
    // published. A library carrying only a SHA-256 therefore never matched: it was re-downloaded on
    // every launch and the install ultimately failed with a mismatch that could not be satisfied.

    private static GameFileEntry MakeSha256File(string dir, byte[] payload, string? hash = null) => new()
    {
        Name = "sha256.jar",
        Path = Path.Combine(dir, "sha256.jar"),
        Url = "http://localhost/sha256.jar",
        Size = payload.Length,
        Hash = hash ?? Convert.ToHexStringLower(SHA256.HashData(payload)),
        HashAlgorithm = FileHashAlgorithm.Sha256,
    };

    [Fact]
    public async Task Sha256Entry_VerifiesAgainstItsSha256Digest()
    {
        var payload = new byte[3072];
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        using var handler = new TrackingHandler(payload, TimeSpan.Zero);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        try
        {
            await installer.InstallAsync([MakeSha256File(dir, payload)]);

            File.Exists(Path.Combine(dir, "sha256.jar")).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Sha256Entry_WithAWrongDigest_StillFailsVerification()
    {
        var payload = new byte[3072];
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        using var handler = new TrackingHandler(payload, TimeSpan.Zero);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        try
        {
            var act = () => installer.InstallAsync(
                [MakeSha256File(dir, payload, hash: new string('f', 64))],
                new InstallOptions { DownloadRetryCount = 1 });

            (await act.Should().ThrowAsync<InvalidDataException>())
                .WithMessage("SHA-256 mismatch*");
            File.Exists(Path.Combine(dir, "sha256.jar")).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Sha256Entry_AlreadyOnDisk_IsNotReDownloaded()
    {
        var payload = new byte[3072];
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir, "sha256.jar"), payload);
        using var handler = new TrackingHandler(payload, TimeSpan.Zero);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        try
        {
            await installer.InstallAsync([MakeSha256File(dir, payload)]);

            handler.RequestCount.Should().Be(0);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }
}
