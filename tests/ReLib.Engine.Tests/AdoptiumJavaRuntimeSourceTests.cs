using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FluentAssertions;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Installer;
using ReLib.Engine.Java.Models;
using ReLib.Engine.Java.Sources;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Java.Tests;

public class AdoptiumJavaRuntimeSourceTests : IDisposable
{
    private const string PackageName = "OpenJDK17U-jre_x64_linux_hotspot_17.0.19_10.tar.gz";
    private const string DownloadUrl = "https://example.com/jdk.tar.gz";

    private const string Api17 =
        "https://api.adoptium.net/v3/assets/latest/17/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse";
    private const string Api21 =
        "https://api.adoptium.net/v3/assets/latest/21/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse";
    private const string Api25 =
        "https://api.adoptium.net/v3/assets/latest/25/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse";

    /// <summary>A real, extractable tar.gz carrying a <c>bin/java</c> under a root directory,
    /// exactly the shape Adoptium ships. Built once so its digest is stable within a run.</summary>
    private static readonly byte[] RuntimeArchive = CreateJavaRuntimeTarGz();

    /// <summary>The digest of the bytes the fake handler actually serves. Computed rather than
    /// pasted: a hardcoded literal drifts the moment the fixture archive changes and turns a
    /// working verifier into a red test.</summary>
    private static readonly string RuntimeArchiveSha256 =
        Convert.ToHexString(SHA256.HashData(RuntimeArchive)).ToLowerInvariant();

    private readonly PathsConfig _paths;

    private readonly JavaRequirement _java17 = new() { MajorVersions = [17] };

    public AdoptiumJavaRuntimeSourceTests()
    {
        // A directory per test instance: the source writes real files, and a path shared with
        // another test class would make the suite order-dependent.
        _paths = new PathsConfig
        {
            RuntimeDirectory = Path.Combine(
                Path.GetTempPath(), "relib-adoptium-tests", Guid.NewGuid().ToString("N")),
        };
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_paths.GetRuntimePath()))
                Directory.Delete(_paths.GetRuntimePath(), recursive: true);
        }
        catch
        {
            // Best effort — a leaked temp directory must not fail a green suite.
        }

        GC.SuppressFinalize(this);
    }

    private string InstallDirFor(int major) =>
        Path.Combine(_paths.GetRuntimePath(), $"adoptium-java-{major}");

    // ── Happy path ───────────────────────────────────────────

    [Fact]
    public async Task DescribeAsync_ReturnsArchivePlanWithoutDownloadingOrWriting()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256)));
        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var plan = await source.DescribeAsync(_java17);

        plan.Should().NotBeNull();
        plan!.Provider.Should().Be("adoptium");
        plan.RuntimeId.Should().Be("jdk-17.0.19+10");
        plan.MajorVersion.Should().Be(17);
        plan.ExecutablePath.Should().Be(
            OperatingSystem.IsWindows() ? "bin/java.exe" : "bin/java");
        plan.Recipe.Should().BeEquivalentTo(new JavaRuntimeTreeRecipe
        {
            Kind = JavaRuntimeTreeRecipeKind.TarGzip,
            StripLeadingPathComponents = 1,
        });
        plan.Artifacts.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new JavaRuntimeArtifact
            {
                Url = DownloadUrl,
                DigestAlgorithm = JavaRuntimeDigestAlgorithm.Sha256,
                Digest = RuntimeArchiveSha256,
                Size = RuntimeArchive.Length,
                RelativePath = PackageName,
            });
        handler.RequestedUrls.Should().Equal(Api17);
        Directory.Exists(_paths.GetRuntimePath()).Should().BeFalse();
    }

    [Fact]
    public async Task DescribeAsync_MissingDigest_RefusesUnverifiedRuntime()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(checksum: null)));
        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var act = () => source.DescribeAsync(_java17);

        await act.Should().ThrowAsync<InvalidDataException>().WithMessage("*SHA-256*");
        handler.RequestedUrls.Should().Equal(Api17);
    }

    [Fact]
    public async Task DescribeAsync_UnsupportedMajor_DoesNotReachNetwork()
    {
        var handler = new MockHttpHandler();
        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var plan = await source.DescribeAsync(new JavaRequirement { MajorVersions = [6] });

        plan.Should().BeNull();
        handler.RequestedUrls.Should().BeEmpty();
    }

    [Fact]
    public async Task DescribeAsync_Cancellation_Propagates()
    {
        var handler = new MockHttpHandler();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256)));
        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var act = () => source.DescribeAsync(_java17, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task TryInstallAsync_ChecksumMatches_ExtractsAndReturnsJavaPath()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256)));
        handler.SetBinaryResponse(DownloadUrl, RuntimeArchive);

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(_java17, _paths);

        javaPath.Should().NotBeNull();
        File.Exists(javaPath).Should().BeTrue("the extracted java binary is what the path points at");
        Path.GetFileNameWithoutExtension(javaPath).Should().Be("java");

        // The archive is scratch space, not part of the installation.
        File.Exists(Path.Combine(InstallDirFor(17), PackageName)).Should().BeFalse();
        File.Exists(Path.Combine(InstallDirFor(17), PackageName + ".part")).Should().BeFalse();
    }

    [Fact]
    public async Task TryInstallAsync_ChecksumCasingDiffers_StillInstalls()
    {
        // Adoptium publishes lowercase hex; Convert.ToHexString produces uppercase. A verifier
        // that compared ordinally would reject every real download.
        var handler = new MockHttpHandler();
        handler.SetResponse(
            Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256.ToUpperInvariant())));
        handler.SetBinaryResponse(DownloadUrl, RuntimeArchive);

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(_java17, _paths);

        javaPath.Should().NotBeNull();
    }

    [Fact]
    public async Task TryInstallAsync_ApiPublishedNoChecksum_InstallsUnverified()
    {
        // package.checksum is not a guaranteed v3 field. Refusing to install would break setups
        // that work today, so the source proceeds and logs instead.
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(checksum: null)));
        handler.SetBinaryResponse(DownloadUrl, RuntimeArchive);

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(_java17, _paths);

        javaPath.Should().NotBeNull();
    }

    // ── Verification failures ────────────────────────────────

    [Fact]
    public async Task TryInstallAsync_ChecksumMismatch_ThrowsAndLeavesNothingBehind()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(new string('a', 64))));
        handler.SetBinaryResponse(DownloadUrl, RuntimeArchive);

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var act = async () => await source.TryInstallAsync(_java17, _paths);

        (await act.Should().ThrowAsync<InvalidDataException>())
            .WithMessage($"*{PackageName}*")
            .WithMessage($"*{RuntimeArchiveSha256}*");

        // Nothing that failed verification may survive for a later run to pick up and extract.
        Directory.Exists(InstallDirFor(17)).Should()
            .BeFalse("an unverified archive must not be left where the extractor would find it");
    }

    [Fact]
    public async Task TryInstallAsync_ChecksumMismatch_DoesNotFallThroughToNextMajorVersion()
    {
        // A bad digest means the bytes are not the bytes Adoptium published — another major
        // version does not fix that, so it must propagate rather than read as "unavailable".
        var handler = new MockHttpHandler();
        handler.SetResponse(Api21, JsonSerializer.Serialize(CreateSampleAsset(new string('b', 64))));
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256)));
        handler.SetBinaryResponse(DownloadUrl, RuntimeArchive);

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var act = async () => await source.TryInstallAsync(
            new JavaRequirement { MajorVersions = [21, 17] }, _paths);

        await act.Should().ThrowAsync<InvalidDataException>();

        handler.RequestedUrls.Should().NotContain(
            Api17, "the mismatch must abort the whole install, not demote it to a fallback");
    }

    // ── API failures ─────────────────────────────────────────

    [Fact]
    public async Task TryInstallAsync_ApiReturnsEmpty_ReturnsNull()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, "[]");

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(_java17, _paths);

        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_ApiReturns404_ReturnsNull()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, null, HttpStatusCode.NotFound);

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(_java17, _paths);

        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_ApiReturnsNoBinary_ReturnsNull()
    {
        var apiResponse = new List<AdoptiumAsset>
        {
            new() { Vendor = "eclipse", Version = new AdoptiumVersion { Major = 17 } },
        };
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, JsonSerializer.Serialize(apiResponse));

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(_java17, _paths);

        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_DownloadUnreachable_ReturnsNull()
    {
        // The API answered but the CDN did not: that really is "this version is unavailable".
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256)));

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(_java17, _paths);

        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_ExtractionCancelled_PropagatesAndCleansInstallDirectory()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256)));
        handler.SetBinaryResponse(DownloadUrl, RuntimeArchive);
        using var cts = new CancellationTokenSource();
        handler.AfterBinaryResponse = cts.Cancel;

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var act = () => source.TryInstallAsync(_java17, _paths, ct: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        Directory.Exists(InstallDirFor(17)).Should().BeFalse();
    }

    // ── Version selection ────────────────────────────────────

    [Fact]
    public async Task TryInstallAsync_RequirementWithMultipleVersions_TriesInOrder()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api21, null, HttpStatusCode.NotFound);
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256)));
        handler.SetBinaryResponse(DownloadUrl, RuntimeArchive);

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(
            new JavaRequirement { MajorVersions = [21, 17] }, _paths);

        javaPath.Should().NotBeNull();
        handler.RequestedUrls.Should().ContainInOrder(Api21, Api17);
    }

    [Fact]
    public async Task TryInstallAsync_NoMatchingVersions_ReturnsNull()
    {
        var handler = new MockHttpHandler();
        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http, new AdoptiumJavaSourceOptions
        {
            SupportedMajorVersions = new HashSet<int> { 17, 21 },
        });

        var javaPath = await source.TryInstallAsync(
            new JavaRequirement { MajorVersions = [8] }, _paths);

        javaPath.Should().BeNull();
        handler.RequestedUrls.Should().BeEmpty("an unsupported major must not reach the network");
    }

    [Fact]
    public async Task TryInstallAsync_EmptyRequirement_TriesAllSupportedDescending()
    {
        var handler = new MockHttpHandler();
        handler.SetResponse(Api25, null, HttpStatusCode.NotFound);
        handler.SetResponse(Api21, null, HttpStatusCode.NotFound);
        handler.SetResponse(Api17, JsonSerializer.Serialize(CreateSampleAsset(RuntimeArchiveSha256)));
        handler.SetBinaryResponse(DownloadUrl, RuntimeArchive);

        using var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http, new AdoptiumJavaSourceOptions
        {
            SupportedMajorVersions = new HashSet<int> { 25, 21, 17 },
        });

        var javaPath = await source.TryInstallAsync(new JavaRequirement(), _paths);

        javaPath.Should().NotBeNull();
        handler.RequestedUrls.Should().ContainInOrder(Api25, Api21, Api17);
    }

    // ── Helpers ──────────────────────────────────────────────

    private static List<AdoptiumAsset> CreateSampleAsset(string? checksum)
    {
        return
        [
            new AdoptiumAsset
            {
                Vendor = "eclipse",
                ReleaseName = "jdk-17.0.19+10",
                Binary = new AdoptiumBinary
                {
                    Os = "linux",
                    Architecture = "x64",
                    ImageType = "jre",
                    JvmImpl = "hotspot",
                    Package = new AdoptiumPackage
                    {
                        Link = DownloadUrl,
                        Checksum = checksum,
                        Name = PackageName,
                        Size = RuntimeArchive.Length,
                    },
                },
                Version = new AdoptiumVersion
                {
                    Major = 17,
                    Minor = 0,
                    Security = 19,
                    Build = 10,
                    Semver = "17.0.19+10",
                },
            },
        ];
    }

    /// <summary>Build a tar.gz shaped like an Adoptium release: every entry under a single root
    /// directory the extractor is expected to strip, with a <c>bin/java</c> for the binary finder
    /// to land on. Both <c>java</c> and <c>java.exe</c> are present so the fixture works on every
    /// platform the suite runs on.</summary>
    private static byte[] CreateJavaRuntimeTarGz()
    {
        const string root = "jdk-17.0.19+10/";
        const UnixFileMode executable =
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
            UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
            UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        using (var tar = new TarWriter(gz, TarEntryFormat.Pax, leaveOpen: true))
        {
            tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, root));
            tar.WriteEntry(new PaxTarEntry(TarEntryType.Directory, root + "bin/"));

            foreach (var name in new[] { root + "bin/java", root + "bin/java.exe" })
            {
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name)
                {
                    Mode = executable,
                    DataStream = new MemoryStream("#!/bin/sh\nexit 0\n"u8.ToArray()),
                });
            }

            tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, root + "release")
            {
                DataStream = new MemoryStream("JAVA_VERSION=\"17.0.19\"\n"u8.ToArray()),
            });
        }

        return ms.ToArray();
    }

    /// <summary>Mock HTTP handler that matches exact URLs and records what was asked for.</summary>
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, (byte[]? Content, HttpStatusCode StatusCode)> _responses = new();
        private readonly List<string> _requested = [];

        /// <summary>Every URL the source requested, in order. Lets a test assert what was
        /// <em>not</em> reached, which is how fall-through behaviour gets pinned.</summary>
        public IReadOnlyList<string> RequestedUrls => _requested;

        public Action? AfterBinaryResponse { get; set; }

        public void SetResponse(string url, string? content, HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _responses[url] = (
                content == null ? null : System.Text.Encoding.UTF8.GetBytes(content),
                statusCode);
        }

        public void SetBinaryResponse(string url, byte[] content, HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _responses[url] = (content, statusCode);
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? "";
            lock (_requested)
                _requested.Add(url);

            if (!_responses.TryGetValue(url, out var response))
                response = (null, HttpStatusCode.NotFound);

            var msg = new HttpResponseMessage(response.StatusCode);
            if (response.Content != null)
            {
                msg.Content = new ByteArrayContent(response.Content);
                if (url == DownloadUrl)
                    AfterBinaryResponse?.Invoke();
            }

            return Task.FromResult(msg);
        }
    }
}
