using System.Net;
using FluentAssertions;
using ReLib.Engine.Java;

namespace ReLib.Engine.Tests;

/// <summary>Tests for Mojang's Java-runtime manifest.
/// <para>Two things about that manifest are easy to get wrong, and getting either wrong makes the
/// Mojang runtime source return nothing on every platform — silently, because the caller swallows
/// the failure and falls through to another vendor. First, it uses its own OS vocabulary
/// (<c>windows-x64</c>, <c>mac-os-arm64</c>) which shares no values with <c>rules[].os.name</c>.
/// Second, each component maps to an <em>array</em> of descriptors, so reaching for
/// <c>component.manifest.url</c> directly throws.</para></summary>
public class JavaRuntimeManifestResolverTests
{
    private const string ManifestUrl = "https://example.invalid/all.json";

    // The real manifest's shape, trimmed to the components that matter. Note mac-os-arm64 and
    // windows-arm64 carry no jre-legacy — that is Mojang saying "not available here".
    private const string ManifestJson = """
    {
      "gamecore": { "java-runtime-gamma": [] },
      "linux": {
        "jre-legacy": [{ "manifest": { "url": "https://example.invalid/linux-legacy.json" },
                         "version": { "name": "8u51" } }],
        "java-runtime-gamma": [{ "manifest": { "url": "https://example.invalid/linux-gamma.json" },
                                 "version": { "name": "17.0.8" } }]
      },
      "linux-i386": {
        "jre-legacy": [{ "manifest": { "url": "https://example.invalid/linux-i386-legacy.json" },
                         "version": { "name": "8u51" } }]
      },
      "mac-os": {
        "jre-legacy": [{ "manifest": { "url": "https://example.invalid/macos-legacy.json" },
                         "version": { "name": "8u51" } }],
        "java-runtime-gamma": [{ "manifest": { "url": "https://example.invalid/macos-gamma.json" },
                                 "version": { "name": "17.0.8" } }]
      },
      "mac-os-arm64": {
        "jre-legacy": [],
        "java-runtime-gamma": [{ "manifest": { "url": "https://example.invalid/macos-arm64-gamma.json" },
                                 "version": { "name": "17.0.8" } }]
      },
      "windows-arm64": {
        "jre-legacy": [],
        "java-runtime-gamma": [{ "manifest": { "url": "https://example.invalid/win-arm64-gamma.json" },
                                 "version": { "name": "17.0.8" } }]
      },
      "windows-x64": {
        "jre-legacy": [{ "manifest": { "url": "https://example.invalid/win-x64-legacy.json" },
                         "version": { "name": "8u51" } }],
        "java-runtime-gamma": [{ "manifest": { "url": "https://example.invalid/win-x64-gamma.json" },
                                 "version": { "name": "17.0.8" } }]
      },
      "windows-x86": {
        "jre-legacy": [{ "manifest": { "url": "https://example.invalid/win-x86-legacy.json" },
                         "version": { "name": "8u51" } }]
      }
    }
    """;

    private static JavaRuntimeManifestResolver Resolver()
        => new(new HttpClient(new StubHandler(ManifestUrl, ManifestJson)), ManifestUrl);

    // ===== OS key vocabulary =====

    [Theory]
    // The bug: looking a rules-style platform name up in this manifest finds nothing. "windows" and
    // "osx" are not keys — "windows-x64" and "mac-os" are.
    [InlineData("windows", "x64", "windows-x64")]
    [InlineData("windows", "x86", "windows-x86")]
    [InlineData("osx", "x64", "mac-os")]
    [InlineData("linux", "x64", "linux")]
    [InlineData("linux", "x86", "linux-i386")]
    public void GetManifestOsKeys_MapsPlatformOntoManifestVocabulary(
        string osName, string archName, string expected)
        => JavaRuntimeManifestResolver.GetManifestOsKeys(osName, archName)
            .Should().Equal(expected);

    [Theory]
    // ARM desktops get a chain: Mojang publishes only the modern components natively, so anything
    // older has to come from the x64 key and run under Rosetta 2 / Windows x64 emulation.
    [InlineData("osx-arm64", "arm64", new[] { "mac-os-arm64", "mac-os" })]
    [InlineData("windows-arm64", "arm64", new[] { "windows-arm64", "windows-x64" })]
    public void GetManifestOsKeys_ArmDesktops_FallBackToTheX64Key(
        string osName, string archName, string[] expected)
        => JavaRuntimeManifestResolver.GetManifestOsKeys(osName, archName)
            .Should().Equal(expected);

    [Theory]
    [InlineData("linux-arm64")]
    [InlineData("linux-arm32")]
    [InlineData("linux-riscv64")]
    public void GetManifestOsKeys_PlatformsMojangDoesNotPublish_ReturnEmpty(string osName)
        => JavaRuntimeManifestResolver.GetManifestOsKeys(osName, "arm64")
            .Should().BeEmpty("an empty chain lets the composite source fall through to a vendor "
                              + "that does publish this platform");

    // ===== Array-shaped component values =====

    [Fact]
    public async Task GetRuntimesForOSAsync_ParsesTheDescriptorArray()
    {
        var runtimes = await Resolver().GetRuntimesForOSAsync("windows-x64");

        runtimes.Should().HaveCount(2);
        runtimes.Single(r => r.Component == "jre-legacy").ManifestUrl
            .Should().Be("https://example.invalid/win-x64-legacy.json");
        runtimes.Single(r => r.Component == "jre-legacy").VersionName.Should().Be("8u51");
        runtimes.Should().OnlyContain(r => r.Os == "windows-x64");
    }

    [Fact]
    public async Task GetRuntimesForOSAsync_ComponentWithEmptyArray_IsOmitted()
    {
        var runtimes = await Resolver().GetRuntimesForOSAsync("mac-os-arm64");

        runtimes.Should().ContainSingle().Which.Component.Should().Be("java-runtime-gamma");
        runtimes.Should().NotContain(r => r.Component == "jre-legacy",
            "an empty array means Mojang publishes no such build for this OS");
    }

    [Fact]
    public async Task GetRuntimesForOSAsync_UnknownOsKey_ReturnsEmpty()
        => (await Resolver().GetRuntimesForOSAsync("haiku")).Should().BeEmpty();

    [Fact]
    public async Task GetRuntimesForOSAsync_KeyWithOnlyEmptyArrays_ReturnsEmpty()
        => (await Resolver().GetRuntimesForOSAsync("gamecore")).Should().BeEmpty();

    private sealed class StubHandler(string url, string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.ToString() == url)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json),
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
