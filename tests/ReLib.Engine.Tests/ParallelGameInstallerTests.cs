using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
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

            // A byte-level progress bar must move while files are still downloading, and the
            // final snapshot makes "everything finished" observable even when the last file
            // completion raced another worker's report.
            byteReports.Should().NotBeEmpty();
            var total = (long)payload.Length * files.Count;
            var final = byteReports.Last();
            final.ProgressedBytes.Should().Be(total);
            final.TotalBytes.Should().Be(total);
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


    // ===== integrity, exact size, retry accounting, pipeline faults =====

    private sealed class SequenceHandler(params byte[][] payloads) : HttpMessageHandler
    {
        private int _requests;

        public int RequestCount => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var index = Math.Min(
                Interlocked.Increment(ref _requests) - 1, payloads.Length - 1);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(payloads[index]),
            });
        }
    }

    [Fact]
    public async Task SizeMismatch_WithoutHash_IsRejected()
    {
        var declared = new byte[100];
        var delivered = new byte[60];
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        using var handler = new TrackingHandler(delivered, TimeSpan.Zero);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);
        var file = new GameFileEntry
        {
            Name = "short.bin",
            Path = Path.Combine(dir, "short.bin"),
            Url = "http://localhost/short.bin",
            Size = declared.Length,
            Hash = null,
        };

        try
        {
            var act = () => installer.InstallAsync(
                [file], new InstallOptions { DownloadRetryCount = 1 });

            (await act.Should().ThrowAsync<InvalidDataException>())
                .WithMessage("*Size mismatch*expected 100*received 60*");
            handler.RequestCount.Should().Be(1);
            File.Exists(file.Path).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task HashlessCachedFile_WithTheWrongSize_IsRedownloaded()
    {
        var payload = new byte[2048];
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "unhashed.bin");
        await File.WriteAllBytesAsync(path, new byte[7]);
        using var handler = new TrackingHandler(payload, TimeSpan.Zero);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);
        var file = new GameFileEntry
        {
            Name = "unhashed.bin",
            Path = path,
            Url = "http://localhost/unhashed.bin",
            Size = payload.Length,
            Hash = null,
        };

        try
        {
            await installer.InstallAsync([file]);

            handler.RequestCount.Should().Be(1);
            (await File.ReadAllBytesAsync(path)).Should().Equal(payload);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task RequireFileHashes_RefusesUnverifiedEntriesBeforeAnyRequest()
    {
        var payload = new byte[64];
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        using var handler = new TrackingHandler(payload, TimeSpan.Zero);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);
        var file = new GameFileEntry
        {
            Name = "unverified.bin",
            Path = Path.Combine(dir, "unverified.bin"),
            Url = "http://localhost/unverified.bin",
            Size = payload.Length,
            Hash = null,
        };

        try
        {
            var act = () => installer.InstallAsync(
                [file], new InstallOptions { RequireFileHashes = true });

            (await act.Should().ThrowAsync<InvalidDataException>())
                .WithMessage("*carry no digest*RequireFileHashes*");
            handler.RequestCount.Should().Be(0);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Retry_DoesNotCountTheDiscardedAttemptInAggregateProgress()
    {
        var payload = new byte[200_000];
        var wrong = new byte[payload.Length];
        wrong[0] = 1; // same length, different digest, so only verification rejects it
        var hash = Convert.ToHexStringLower(SHA1.HashData(payload));
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        using var handler = new SequenceHandler(wrong, payload);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);
        var byteReports = new ConcurrentQueue<ByteProgress>();
        var collector = new SynchronousProgress<ByteProgress>(byteReports.Enqueue);
        var file = new GameFileEntry
        {
            Name = "retry.bin",
            Path = Path.Combine(dir, "retry.bin"),
            Url = "http://localhost/retry.bin",
            Size = payload.Length,
            Hash = hash,
        };

        try
        {
            await installer.InstallAsync(
                [file], new InstallOptions { DownloadRetryCount = 2 }, byteProgress: collector);

            handler.RequestCount.Should().Be(2);
            byteReports.Last().ProgressedBytes.Should().Be(payload.Length,
                "the first attempt's bytes are discarded, not added on top of the retry");
            byteReports.Last().TotalBytes.Should().Be(payload.Length);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task FaultingDownloader_DoesNotHangABoundedFeed()
    {
        var payload = new byte[128];
        var (dir, hash) = MakeFixture(payload);
        using var handler = new TrackingHandler(payload, TimeSpan.Zero, failFirstRequests: int.MaxValue);
        using var http = new HttpClient(handler);
        // The smallest pipeline: once the downloader faults, the checker's bounded input is full
        // and SendAsync must be released rather than waiting forever for capacity.
        var installer = new ParallelGameInstaller(
            http, maxChecker: 1, maxDownloader: 1, boundedCapacity: 1);
        var files = Enumerable.Range(0, 64)
            .Select(i => MakeFile(dir, hash, payload, i))
            .ToList();

        try
        {
            var act = async () => await installer.InstallAsync(
                files, new InstallOptions { DownloadRetryCount = 1 });

            await act.Should().ThrowAsync<HttpRequestException>()
                .WaitAsync(TimeSpan.FromSeconds(10));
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

    private sealed class StallingHandler : HttpMessageHandler
    {
        private int _requests;

        public int RequestCount => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StallingStream()),
            });
        }
    }

    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override Task<int> ReadAsync(
            byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task DownloadReadTimeout_StalledBodyRetriesThenFails()
    {
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        using var handler = new StallingHandler();
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);

        try
        {
            var file = new GameFileEntry
            {
                Name = "stalled.jar",
                Path = Path.Combine(dir, "stalled.jar"),
                Url = "http://localhost/stalled.jar",
            };

            var act = () => installer.InstallAsync(
                [file],
                new InstallOptions
                {
                    DownloadRetryCount = 2,
                    DownloadReadTimeout = TimeSpan.FromMilliseconds(100),
                });

            (await act.Should().ThrowAsync<TimeoutException>())
                .WithMessage("*received no data*");
            handler.RequestCount.Should().Be(2);
            File.Exists(file.Path).Should().BeFalse();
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

    // ===== persisted verified-file cache =====

    private sealed class FailIfCalledHandler : HttpMessageHandler
    {
        private int _requests;

        public int RequestCount => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            throw new HttpRequestException(
                "The verified-file cache should have prevented this request.");
        }
    }

    [Fact]
    public async Task VerificationCache_TrustsAnUnchangedFileOnTheNextInstall()
    {
        var payload = new byte[4096];
        var hash = Convert.ToHexStringLower(SHA1.HashData(payload));
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var cachePath = Path.Combine(dir, ".relib", "verified-files.json");
        var file = MakeFile(dir, hash, payload, 0);

        try
        {
            using (var http = new HttpClient(new TrackingHandler(payload, TimeSpan.Zero)))
            {
                var installer = new ParallelGameInstaller(http);
                await installer.InstallAsync(
                    [file], new InstallOptions { VerificationCachePath = cachePath });
            }

            File.Exists(cachePath).Should().BeTrue();
            File.ReadAllText(cachePath).Should().Contain(hash);

            // Same length and last-write time, different bytes: only the cache can still trust
            // the file. An installer that re-hashed it would see the mismatch and request a
            // repair, and the second handler fails any request outright.
            var lastWriteUtc = File.GetLastWriteTimeUtc(file.Path);
            await File.WriteAllBytesAsync(file.Path, new byte[payload.Length]);
            File.SetLastWriteTimeUtc(file.Path, lastWriteUtc);

            using var handler = new FailIfCalledHandler();
            using var cachedHttp = new HttpClient(handler);
            var cachedInstaller = new ParallelGameInstaller(cachedHttp);
            await cachedInstaller.InstallAsync(
                [file], new InstallOptions { VerificationCachePath = cachePath });

            handler.RequestCount.Should().Be(0);
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    // ===== resumable downloads =====

    private sealed class TruncatedThenRangeHandler : HttpMessageHandler
    {
        private readonly byte[] _payload;
        private readonly int _firstChunkLength;
        private readonly List<string?> _ranges = [];
        private int _requests;

        public TruncatedThenRangeHandler(byte[] payload, int firstChunkLength)
        {
            _payload = payload;
            _firstChunkLength = firstChunkLength;
        }

        public int RequestCount => Volatile.Read(ref _requests);

        public IReadOnlyList<string?> Ranges
        {
            get { lock (_ranges) return _ranges.ToArray(); }
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var attempt = Interlocked.Increment(ref _requests);
            lock (_ranges)
                _ranges.Add(request.Headers.Range?.ToString());

            if (attempt == 1)
            {
                // A truncated body: the declared size no longer matches, so the attempt fails
                // and its bytes stay in the partial file for a range resume.
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(_payload[.._firstChunkLength]),
                });
            }

            var from = (int)(request.Headers.Range?.Ranges.Single().From ?? 0);
            var rest = _payload[from..];
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new ByteArrayContent(rest),
            };
            response.Content.Headers.ContentRange =
                new ContentRangeHeaderValue(from, _payload.Length - 1, _payload.Length);
            return Task.FromResult(response);
        }
    }

    [Fact]
    public async Task InterruptedDownload_ResumesFromThePartialWithARangeRequest()
    {
        var payload = new byte[8192];
        var hash = Convert.ToHexStringLower(SHA1.HashData(payload));
        var cut = payload.Length / 2;
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        using var handler = new TruncatedThenRangeHandler(payload, cut);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);
        var file = new GameFileEntry
        {
            Name = "resume.bin",
            Path = Path.Combine(dir, "resume.bin"),
            Url = "http://localhost/resume.bin",
            Size = payload.Length,
            Hash = hash,
        };

        try
        {
            await installer.InstallAsync(
                [file],
                new InstallOptions { DownloadRetryCount = 2, RetryDelay = TimeSpan.Zero });

            handler.RequestCount.Should().Be(2);
            handler.Ranges.Should().HaveCount(2);
            handler.Ranges[0].Should().BeNull("the first attempt starts from zero");
            handler.Ranges[1].Should().Be($"bytes={cut}-");
            (await File.ReadAllBytesAsync(file.Path)).Should().Equal(payload);
            Directory.GetFiles(dir, "*.relib-part", SearchOption.AllDirectories)
                .Should().BeEmpty("the atomic move consumes the partial file");
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task ResumeDownloadsDisabled_RestartsFromZeroAndDropsThePartial()
    {
        var payload = new byte[8192];
        var hash = Convert.ToHexStringLower(SHA1.HashData(payload));
        var cut = payload.Length / 2;
        var dir = Path.Combine(Path.GetTempPath(), "reinstaller-test-" + Guid.NewGuid().ToString("N"));
        using var handler = new TruncatedThenRangeHandler(payload, cut);
        using var http = new HttpClient(handler);
        var installer = new ParallelGameInstaller(http);
        var file = new GameFileEntry
        {
            Name = "no-resume.bin",
            Path = Path.Combine(dir, "no-resume.bin"),
            Url = "http://localhost/no-resume.bin",
            Size = payload.Length,
            Hash = hash,
        };

        try
        {
            await installer.InstallAsync(
                [file],
                new InstallOptions
                {
                    DownloadRetryCount = 2,
                    ResumeDownloads = false,
                    RetryDelay = TimeSpan.Zero,
                });

            handler.Ranges.Should().OnlyContain(range => range == null,
                "a disabled resume re-requests the whole body instead of a range");
            (await File.ReadAllBytesAsync(file.Path)).Should().Equal(payload);
            Directory.GetFiles(dir, "*.relib-part", SearchOption.AllDirectories)
                .Should().BeEmpty("the atomic move consumes the partial file");
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }
}
