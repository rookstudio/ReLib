using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Sources.Upstream.Mojang;
using ReLib.Meta.Sources.Upstream.Mojang.Client;

namespace ReLib.Meta.Sources.Upstream.Tests;

/// <summary>Pins the two properties a plan depends on: every version JSON is verified against the
/// digest its manifest published, and a shape this mapper cannot place is refused next to the
/// missing field rather than mapped onto a default that fails at launch.</summary>
public sealed class MojangUpstreamSourceTests
{
    private const string VersionUrl = "https://piston-meta.mojang.com/v1/packages/deadbeef/1.20.1.json";
    private const string Version = "1.20.1";

    private const string Complete = """
        {
          "id": "1.20.1",
          "type": "release",
          "mainClass": "net.minecraft.client.main.Main",
          "javaVersion": { "component": "java-runtime-gamma", "majorVersion": 17 },
          "downloads": {
            "client": {
              "url": "https://piston-data.mojang.com/v1/objects/abc/client.jar",
              "sha1": "c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1",
              "size": 24
            }
          },
          "assetIndex": {
            "id": "5",
            "sha1": "a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5",
            "url": "https://piston-meta.mojang.com/v1/packages/a5/5.json",
            "size": 400,
            "totalSize": 700
          },
          "arguments": {
            "game": ["--username", { "value": "--demo", "rules": [{ "action": "allow" }] }],
            "jvm": [{ "value": ["-Xss1M", "-Dfoo=bar"] }]
          },
          "libraries": [
            {
              "name": "com.example:resolved:1.0",
              "downloads": {
                "artifact": {
                  "url": "https://libraries.minecraft.net/com/example/resolved-1.0.jar",
                  "sha1": "a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1",
                  "size": 4
                },
                "classifiers": {
                  "natives-linux": {
                    "url": "https://libraries.minecraft.net/com/example/resolved/1.0/n.jar",
                    "sha1": "e4e4e4e4e4e4e4e4e4e4e4e4e4e4e4e4e4e4e4e4",
                    "size": 7
                  },
                  "without-url": { "sha1": "0000000000000000000000000000000000000000" }
                }
              },
              "natives": { "linux": "natives-linux" },
              "rules": [{ "action": "allow", "os": { "name": "linux" } }],
              "extract": { "exclude": ["META-INF/"] }
            },
            {
              "name": "com.example:coordinate:2.0",
              "url": "https://maven.example.com/"
            }
          ]
        }
        """;

    [Fact]
    public async Task Index_RecommendsReleasesAndNeverSnapshots()
    {
        var client = new FakeClient(
            Manifest(VersionUrl, Sha1Of(Complete), "release", "24w14a", "snapshot"));

        var index = await new MojangUpstreamSource(client).GetIndexAsync();

        index.Should().HaveCount(2);
        index[0].Uid.Should().Be(WellKnownUids.Minecraft);
        index[0].Kind.Should().Be(ComponentKind.Game);
        index[0].McVersion.Should().Be(Version);
        index[0].Recommended.Should().BeTrue();
        index[1].Recommended.Should().BeFalse("a snapshot is offered, never recommended");
    }

    [Fact]
    public async Task Component_VerifiesTheManifestDigestBeforeParsing()
    {
        var wrong = new string('0', 40);
        var client = new FakeClient(Manifest(VersionUrl, wrong), Encoding.UTF8.GetBytes(Complete));

        var act = () => new MojangUpstreamSource(client)
            .GetComponentAsync(WellKnownUids.Minecraft, Version);

        (await act.Should().ThrowAsync<MalformedResponseException>())
            .WithMessage($"*hashed to*{wrong}*");
    }

    [Fact]
    public async Task Component_RefusesMetadataOverThePolicyCeiling()
    {
        var client = new FakeClient(
            Manifest(VersionUrl, Sha1Of(Complete)),
            new byte[MojangUpstreamSource.MaxMetadataBytes + 1]);

        var act = () => new MojangUpstreamSource(client)
            .GetComponentAsync(WellKnownUids.Minecraft, Version);

        await act.Should().ThrowAsync<MalformedResponseException>()
            .WithMessage("*metadata ceiling*");
    }

    [Fact]
    public async Task Component_RefusesAVersionWithoutAMainClass()
    {
        var json = """{ "id": "1.20.1" }""";
        var client = new FakeClient(
            Manifest(VersionUrl, Sha1Of(json)), Encoding.UTF8.GetBytes(json));

        var act = () => new MojangUpstreamSource(client)
            .GetComponentAsync(WellKnownUids.Minecraft, Version);

        await act.Should().ThrowAsync<MalformedResponseException>()
            .WithMessage("*mainClass*");
    }

    [Fact]
    public async Task Component_RefusesALibraryWithoutACoordinate()
    {
        var json = """
            { "id": "1.20.1", "mainClass": "M",
              "libraries": [ { "url": "https://x/" } ] }
            """;
        var client = new FakeClient(
            Manifest(VersionUrl, Sha1Of(json)), Encoding.UTF8.GetBytes(json));

        var act = () => new MojangUpstreamSource(client)
            .GetComponentAsync(WellKnownUids.Minecraft, Version);

        await act.Should().ThrowAsync<MalformedResponseException>()
            .WithMessage("*Maven coordinate*");
    }

    [Fact]
    public async Task Component_RefusesARuleWithoutAnAction()
    {
        var json = """
            { "id": "1.20.1", "mainClass": "M",
              "libraries": [ { "name": "a:b:1",
                "rules": [ { "os": { "name": "linux" } } ] } ] }
            """;
        var client = new FakeClient(
            Manifest(VersionUrl, Sha1Of(json)), Encoding.UTF8.GetBytes(json));

        var act = () => new MojangUpstreamSource(client)
            .GetComponentAsync(WellKnownUids.Minecraft, Version);

        await act.Should().ThrowAsync<MalformedResponseException>()
            .WithMessage("*no action*");
    }

    [Fact]
    public async Task Component_DoesNotFetchForAnotherEcosystem()
    {
        var client = new FakeClient(Manifest(VersionUrl, Sha1Of(Complete)));

        var answer = await new MojangUpstreamSource(client)
            .GetComponentAsync("net.fabricmc.fabric-loader", "0.15.11");

        answer.Should().BeNull();
        client.ManifestCalls.Should().Be(0);
        client.VersionCalls.Should().Be(0);
    }

    [Fact]
    public async Task Component_DoesNotInventAVersionTheManifestLacks()
    {
        var client = new FakeClient(Manifest(VersionUrl, Sha1Of(Complete)));

        var answer = await new MojangUpstreamSource(client)
            .GetComponentAsync(WellKnownUids.Minecraft, "1.21.4");

        answer.Should().BeNull();
        client.VersionCalls.Should().Be(0);
    }

    [Fact]
    public async Task Mapping_CarriesEverythingAPlanIsDerivedFrom()
    {
        var client = new FakeClient(
            Manifest(VersionUrl, Sha1Of(Complete)), Encoding.UTF8.GetBytes(Complete));

        var component = await new MojangUpstreamSource(client)
            .GetComponentAsync(WellKnownUids.Minecraft, Version);

        component.Should().NotBeNull();
        component!.Version.Should().Be(Version);
        component.Order.Should().Be(-2);
        component.MainJarSha1.Should().Be("c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1c1");
        component.MainJarSize.Should().Be(24);
        component.AssetIndex!.Id.Should().Be("5");
        component.AssetIndex.Size.Should().Be(400);
        component.AssetIndex.TotalSize.Should().Be(700);
        component.JavaRequirement!.MajorVersions.Should().Equal([17]);
        component.Fragment!.MainClass.Should().Be("net.minecraft.client.main.Main");
        component.Fragment.GameArguments.Should().HaveCount(2);
        component.Fragment.JvmArguments.Should().ContainSingle()
            .Which.Values.Should().Equal(["-Xss1M", "-Dfoo=bar"]);

        var library = component.Fragment.Libraries[0];
        library.Rules.Should().ContainSingle().Which.OsName.Should().Be("linux");
        library.Natives!.Natives.Should().ContainKey("linux");
        library.Size.Should().Be(4);
        library.Classifiers.Should().ContainKey("natives-linux");
        library.Classifiers.Should().NotContainKey("without-url",
            "a classifier with no URL cannot be fetched");
        library.ExtractExcludes.Should().Equal(["META-INF/"]);
        library.MavenBaseUrl.Should().BeNull("a resolved url is the one answer to where it is");

        var coordinate = component.Fragment.Libraries[1];
        coordinate.Url.Should().BeNull();
        coordinate.MavenBaseUrl.Should().Be("https://maven.example.com/");
    }

    [Fact]
    public async Task Mapping_TakesReleaseMetadataFromTheManifestEntryWhenVersionOmitsIt()
    {
        var json = """
            { "id": "1.20.1", "mainClass": "M" }
            """;
        var manifest = """
            {
              "latest": { "release": "1.20.1" },
              "versions": [ {
                "id": "1.20.1", "type": "release", "url": "URL",
                "sha1": "SHA1", "releaseTime": "2023-06-12T13:25:51+00:00"
              } ]
            }
            """.Replace("URL", VersionUrl, StringComparison.Ordinal)
              .Replace("SHA1", Sha1Of(json), StringComparison.Ordinal);
        var client = new FakeClient(manifest, Encoding.UTF8.GetBytes(json));

        var component = await new MojangUpstreamSource(client)
            .GetComponentAsync(WellKnownUids.Minecraft, Version);

        component!.ReleaseType.Should().Be("release");
        component.ReleaseTime.Should().Be("2023-06-12T13:25:51+00:00");
    }

    [Fact]
    public async Task Manifest_WithNoAddressableVersionIsRefused()
    {
        var client = new FakeClient("""{ "versions": [] }""");

        var act = () => new MojangUpstreamSource(client).GetIndexAsync();

        await act.Should().ThrowAsync<MalformedResponseException>()
            .WithMessage("*listed no version*");
    }

    [Fact]
    public async Task Manifest_ThatIsNotTheExpectedShapeIsRefused()
    {
        var client = new FakeClient("not json at all");

        var act = () => new MojangUpstreamSource(client).GetIndexAsync();

        await act.Should().ThrowAsync<MalformedResponseException>()
            .WithMessage("*not the shape expected*");
    }

    [Fact]
    public async Task Manifest_NetworkFailureIsUnavailableRatherThanEmpty()
    {
        var client = new FakeClient(manifestError: new HttpRequestException("404 (Not Found)"));

        var act = () => new MojangUpstreamSource(client).GetIndexAsync();

        await act.Should().ThrowAsync<MetaSourceUnavailableException>()
            .WithMessage("*404*");
    }

    private static string Manifest(string url, string sha1, string type = "release")
        => $$"""
            {
              "latest": { "release": "{{Version}}" },
              "versions": [ {
                "id": "{{Version}}", "type": "{{type}}", "url": "{{url}}",
                "sha1": "{{sha1}}", "releaseTime": "2023-06-12T13:25:51+00:00"
              } ]
            }
            """;

    private static string Manifest(
        string url, string sha1, string type, string snapshotId, string snapshotType)
        => $$"""
            {
              "latest": { "release": "{{Version}}", "snapshot": "{{snapshotId}}" },
              "versions": [
                { "id": "{{Version}}", "type": "{{type}}", "url": "{{url}}",
                  "sha1": "{{sha1}}", "releaseTime": "2023-06-12T13:25:51+00:00" },
                { "id": "{{snapshotId}}", "type": "{{snapshotType}}", "url": "{{url}}",
                  "sha1": "{{sha1}}", "releaseTime": "2024-04-01T00:00:00+00:00" }
              ]
            }
            """;

    private static string Sha1Of(string json)
        => Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(json)));

    private sealed class FakeClient(
        string? manifest = null,
        byte[]? version = null,
        Exception? manifestError = null) : IPistonMetaClient
    {
        public int ManifestCalls { get; private set; }

        public int VersionCalls { get; private set; }

        public Task<string> GetManifestAsync(CancellationToken ct = default)
        {
            ManifestCalls++;
            return manifestError is null
                ? Task.FromResult(manifest ?? "{}")
                : Task.FromException<string>(manifestError);
        }

        public Task<string> GetVersionAsync(string url, CancellationToken ct = default)
            => Task.FromResult(Encoding.UTF8.GetString(version ?? []));

        public Task<byte[]> GetVersionBytesAsync(string url, CancellationToken ct = default)
        {
            VersionCalls++;
            return Task.FromResult(version ?? []);
        }
    }
}
