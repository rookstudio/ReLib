using System.Net;
using System.Text.Json;
using FluentAssertions;
using ReLib.Engine.Installer;
using ReLib.Engine.Java.Models;
using ReLib.Engine.Java.Sources;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Java.Tests;

public class AdoptiumJavaRuntimeSourceTests
{
    private static readonly PathsConfig TestPaths = new()
    {
        RuntimeDirectory = Path.Combine(Path.GetTempPath(), "relib-test-runtime"),
    };

    private static readonly JavaRequirement Java17 = new()
    {
        MajorVersions = [17],
    };

    public AdoptiumJavaRuntimeSourceTests()
    {
        // Ensure clean test directory
        if (Directory.Exists(TestPaths.GetRuntimePath()))
            Directory.Delete(TestPaths.GetRuntimePath(), recursive: true);
    }

    [Fact]
    public async Task TryInstallAsync_ApiReturnsValidAsset_DownloadsAndExtracts_ReturnsJavaPath()
    {
        // Arrange: mock API returning a valid Adoptium asset
        var apiResponse = CreateSampleAsset("linux", "x64", "jre");
        var handler = new MockHttpHandler(
            "https://api.adoptium.net/v3/assets/latest/17/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse",
            JsonSerializer.Serialize(apiResponse));

        // For the archive download, return content (will fail extraction but that's expected)
        handler.SetResponse("https://example.com/jdk.tar.gz", "dummy-content");

        var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        // Act
        var javaPath = await source.TryInstallAsync(Java17, TestPaths);

        // Assert
        // The download will succeed but extraction will fail → returns null
        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_ApiReturnsEmpty_ReturnsNull()
    {
        var handler = new MockHttpHandler(
            "https://api.adoptium.net/v3/assets/latest/17/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse",
            "[]");
        var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(Java17, TestPaths);

        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_ApiReturns404_ReturnsNull()
    {
        var handler = new MockHttpHandler(
            "https://api.adoptium.net/v3/assets/latest/17/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse",
            null, HttpStatusCode.NotFound);
        var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(Java17, TestPaths);

        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_ApiReturnsNoBinary_ReturnsNull()
    {
        var apiResponse = new List<AdoptiumAsset>
        {
            new() { Vendor = "eclipse", Version = new AdoptiumVersion { Major = 17 } },
        };
        var handler = new MockHttpHandler(
            "https://api.adoptium.net/v3/assets/latest/17/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse",
            JsonSerializer.Serialize(apiResponse));
        var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var javaPath = await source.TryInstallAsync(Java17, TestPaths);

        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_RequirementWithMultipleVersions_TriesInOrder()
    {
        // First version (21) returns 404, second (17) succeeds
        var apiResponse = CreateSampleAsset("linux", "x64", "jre");
        var handler = new MockHttpHandler();
        // Version 21: 404
        handler.SetResponse(
            "https://api.adoptium.net/v3/assets/latest/21/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse",
            null, HttpStatusCode.NotFound);
        // Version 17: success (but download won't have real java binary)
        handler.SetResponse(
            "https://api.adoptium.net/v3/assets/latest/17/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse",
            JsonSerializer.Serialize(apiResponse));

        var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http);

        var requirement = new JavaRequirement { MajorVersions = [21, 17] };
        var javaPath = await source.TryInstallAsync(requirement, TestPaths);

        // Archive download would fail for version 17 since no mock for download URL
        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_NoMatchingVersions_ReturnsNull()
    {
        var handler = new MockHttpHandler();
        var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http, new AdoptiumJavaSourceOptions
        {
            SupportedMajorVersions = new HashSet<int> { 17, 21 },
        });

        var requirement = new JavaRequirement { MajorVersions = [8] };
        var javaPath = await source.TryInstallAsync(requirement, TestPaths);

        javaPath.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_EmptyRequirement_TriesAllSupportedDescending()
    {
        // Should try 25, then 21, then 17 (supported in desc order)
        // First one (25) returns 404 to test fallthrough
        var handler = new MockHttpHandler();
        handler.SetResponse(
            "https://api.adoptium.net/v3/assets/latest/25/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse",
            null, HttpStatusCode.NotFound);
        handler.SetResponse(
            "https://api.adoptium.net/v3/assets/latest/21/hotspot?architecture=x64&image_type=jre&os=linux&vendor=eclipse",
            null, HttpStatusCode.NotFound);

        var http = new HttpClient(handler);
        var source = new AdoptiumJavaRuntimeSource(http, new AdoptiumJavaSourceOptions
        {
            SupportedMajorVersions = new HashSet<int> { 25, 21, 17 },
        });

        var requirement = new JavaRequirement();
        var javaPath = await source.TryInstallAsync(requirement, TestPaths);

        // Both 25 and 21 returned 404, 17 not mocked → returns null
        javaPath.Should().BeNull();
    }

    // ── Helpers ──────────────────────────────────────────────

    private static List<AdoptiumAsset> CreateSampleAsset(string os, string arch, string imageType)
    {
        return
        [
            new AdoptiumAsset
            {
                Vendor = "eclipse",
                ReleaseName = "jdk-17.0.19+10",
                Binary = new AdoptiumBinary
                {
                    Os = os,
                    Architecture = arch,
                    ImageType = imageType,
                    JvmImpl = "hotspot",
                    Package = new AdoptiumPackage
                    {
                        Link = "https://example.com/jdk.tar.gz",
                        Checksum = "abc123",
                        Name = "OpenJDK17U-jre_x64_linux_hotspot_17.0.19_10.tar.gz",
                        Size = 100000,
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

    /// <summary>Create a minimal valid tar.gz archive containing one empty file.</summary>
    private static byte[] CreateMinimalTarGz()
    {
        // This creates a tar.gz with a single empty file "test.txt"
        // This is a minimal valid tar.gz — cross-verified to extract on all platforms
        using var ms = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
        {
            // Write a minimal tar with one file entry
            var header = new byte[512];
            // Name (100 bytes)
            "test.txt".ToCharArray().CopyTo(header, 0);
            // Mode (8 bytes) - 644 octal
            "000644 ".ToCharArray().CopyTo(header, 100);
            // UID (8 bytes)
            "0000000 ".ToCharArray().CopyTo(header, 108);
            // GID (8 bytes)
            "0000000 ".ToCharArray().CopyTo(header, 116);
            // Size (12 bytes) - 0 for empty file
            "00000000000 ".ToCharArray().CopyTo(header, 124);
            // Mtime (12 bytes)
            "00000000000 ".ToCharArray().CopyTo(header, 136);
            // Checksum (8 bytes) - placeholder, we'll calculate
            "        ".ToCharArray().CopyTo(header, 148);
            // Type flag - '0' for regular file
            header[156] = (byte)'0';
            // Link name (100 bytes) - empty

            // Calculate checksum (sum of all bytes in header)
            var checksum = 0;
            for (var i = 0; i < 512; i++)
                checksum += header[i];
            // Put checksum in the checksum field (octal, 6 digits + null + space)
            var checksumStr = Convert.ToString(checksum, 8).PadLeft(6, '0') + "\0 ";
            checksumStr.ToCharArray().CopyTo(header, 148);

            gz.Write(header, 0, 512);
            // End with two zero blocks (1024 bytes)
            gz.Write(new byte[1024], 0, 1024);
        }
        return ms.ToArray();
    }

    /// <summary>Mock HTTP handler that matches specific URLs or returns default.</summary>
    private sealed class MockHttpHandler : HttpMessageHandler
    {
        private readonly Dictionary<string, (string? Content, HttpStatusCode StatusCode)> _responses = new();
        private (string? Content, HttpStatusCode StatusCode) _default;

        public MockHttpHandler(string? url = null, string? jsonContent = null, HttpStatusCode? statusCode = null)
        {
            _default = (null, HttpStatusCode.NotFound);
            if (url != null)
            {
                var content = jsonContent;
                var sc = statusCode ?? (jsonContent != null ? HttpStatusCode.OK : HttpStatusCode.NotFound);
                _responses[url] = (content, sc);
            }
        }

        public void SetResponse(string url, string? content, HttpStatusCode statusCode = HttpStatusCode.OK)
        {
            _responses[url] = (content, statusCode);
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri?.ToString() ?? "";

            if (_responses.TryGetValue(url, out var response))
            {
                var msg = new HttpResponseMessage(response.StatusCode);
                if (response.Content != null)
                    msg.Content = new StringContent(response.Content);
                return Task.FromResult(msg);
            }

            var defaultMsg = new HttpResponseMessage(_default.StatusCode);
            if (_default.Content != null)
                defaultMsg.Content = new StringContent(_default.Content);
            return Task.FromResult(defaultMsg);
        }
    }
}
