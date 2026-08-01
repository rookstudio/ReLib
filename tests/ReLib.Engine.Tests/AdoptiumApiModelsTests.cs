using FluentAssertions;
using System.Text.Json;
using ReLib.Engine.Java.Models;

namespace ReLib.Engine.Java.Tests;

public class AdoptiumApiModelsTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public void Deserialize_FullAsset_ReturnsAllFields()
    {
        var json = """
        {
            "binary": {
                "architecture": "x64",
                "download_count": 12345,
                "heap_size": "normal",
                "image_type": "jre",
                "jvm_impl": "hotspot",
                "os": "linux",
                "package": {
                    "checksum": "abc123def456",
                    "checksum_link": "https://example.com/checksum",
                    "download_count": 6789,
                    "link": "https://example.com/OpenJDK17U-jre_x64_linux_hotspot_17.0.19_10.tar.gz",
                    "metadata_link": "https://example.com/metadata",
                    "name": "OpenJDK17U-jre_x64_linux_hotspot_17.0.19_10.tar.gz",
                    "signature_link": "https://example.com/signature",
                    "size": 52428800
                },
                "project": "jdk",
                "scm_ref": "jdk-17.0.19+10",
                "updated_at": "2024-03-15T12:00:00Z"
            },
            "release_link": "https://api.adoptium.net/v3/release/123",
            "release_name": "jdk-17.0.19+10",
            "vendor": "eclipse",
            "version": {
                "build": 10,
                "major": 17,
                "minor": 0,
                "openjdk_version": "17.0.19+10",
                "security": 19,
                "semver": "17.0.19+10"
            }
        }
        """;

        var asset = JsonSerializer.Deserialize<AdoptiumAsset>(json, JsonOptions);

        asset.Should().NotBeNull();
        asset!.Vendor.Should().Be("eclipse");
        asset.ReleaseName.Should().Be("jdk-17.0.19+10");

        asset.Binary.Should().NotBeNull();
        asset.Binary!.Os.Should().Be("linux");
        asset.Binary.Architecture.Should().Be("x64");
        asset.Binary.ImageType.Should().Be("jre");
        asset.Binary.JvmImpl.Should().Be("hotspot");

        asset.Binary.Package.Should().NotBeNull();
        asset.Binary.Package!.Link.Should().Be("https://example.com/OpenJDK17U-jre_x64_linux_hotspot_17.0.19_10.tar.gz");
        asset.Binary.Package.Checksum.Should().Be("abc123def456");
        asset.Binary.Package.Name.Should().Be("OpenJDK17U-jre_x64_linux_hotspot_17.0.19_10.tar.gz");
        asset.Binary.Package.Size.Should().Be(52428800);

        asset.Version.Should().NotBeNull();
        asset.Version!.Major.Should().Be(17);
        asset.Version.Minor.Should().Be(0);
        asset.Version.Security.Should().Be(19);
        asset.Version.Build.Should().Be(10);
        asset.Version.Semver.Should().Be("17.0.19+10");
        asset.Version.OpenJdkVersion.Should().Be("17.0.19+10");
    }

    [Fact]
    public void Deserialize_EmptyArray_ReturnsEmpty()
    {
        var assets = JsonSerializer.Deserialize<List<AdoptiumAsset>>("[]", JsonOptions);
        assets.Should().NotBeNull();
        assets!.Should().BeEmpty();
    }

    [Fact]
    public void Deserialize_ArrayWithAsset_Works()
    {
        var json = """
        [
            {
                "binary": {
                    "os": "linux",
                    "architecture": "x64",
                    "image_type": "jre",
                    "jvm_impl": "hotspot",
                    "package": {
                        "link": "https://example.com/jdk.tar.gz",
                        "checksum": "abc",
                        "name": "jdk.tar.gz",
                        "size": 1000
                    }
                },
                "version": { "major": 21, "semver": "21.0.1+12" },
                "vendor": "eclipse"
            }
        ]
        """;

        var assets = JsonSerializer.Deserialize<List<AdoptiumAsset>>(json, JsonOptions);

        assets.Should().NotBeNull();
        assets!.Should().HaveCount(1);
        assets![0]!.Binary!.Os.Should().Be("linux");
        assets[0]!.Version!.Major.Should().Be(21);
    }

    [Fact]
    public void Deserialize_PartialData_DoesNotThrow()
    {
        var asset = JsonSerializer.Deserialize<AdoptiumAsset>("{}", JsonOptions);
        asset.Should().NotBeNull();
        asset!.Binary.Should().BeNull();
        asset.Version.Should().BeNull();
        asset.Vendor.Should().BeNull();
    }
}
