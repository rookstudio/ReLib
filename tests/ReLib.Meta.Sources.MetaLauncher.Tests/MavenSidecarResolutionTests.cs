using FluentAssertions;
using ReLib.Meta.Sources.MetaLauncher.Client;

namespace ReLib.Meta.Sources.MetaLauncher.Tests;

/// <summary>Locks the behaviour that closes the real-Fabric-install gap: a loader component whose
/// libraries are bare Maven coordinates with no digest is resolved, while on the network, into one
/// carrying a verifiable SHA-1 and exact size read from each artifact's own <c>.sha1</c> sidecar and
/// HEAD size — the promise a verifying installer needs.</summary>
public class MavenSidecarResolutionTests
{
    private const string FabricJson = """
    {
        "formatVersion": 1,
        "libraries": [
            { "name": "org.ow2.asm:asm:9.10.1", "url": "https://maven.fabricmc.net/" },
            { "name": "net.fabricmc:fabric-loader:0.19.3", "url": "https://maven.fabricmc.net" }
        ],
        "mainClass": "net.fabricmc.loader.impl.launch.knot.KnotClient",
        "name": "Fabric Loader",
        "uid": "net.fabricmc.fabric-loader",
        "version": "0.19.3"
    }
    """;

    private const string AsmSha1 = "ada2141c0cc52ee8f5c48cd5fa4ce0e794f22236";
    private const string LoaderSha1 = "ff9e65cffca4a67f31523e1807fe0855940fcbfa";

    /// <summary>Serves the loader JSON for the component URL, a <c>.sha1</c> for each library jar,
    /// and a HEAD size. A jar with no mapped sidecar answers 404 (null), the ordinary "no digest
    /// published here" case.</summary>
    private sealed class SidecarClient : IMetaLauncherHttpClient
    {
        private readonly Dictionary<string, string> _sha1 = new()
        {
            ["https://maven.fabricmc.net/org/ow2/asm/asm/9.10.1/asm-9.10.1.jar.sha1"] = AsmSha1,
            ["https://maven.fabricmc.net/net/fabricmc/fabric-loader/0.19.3/fabric-loader-0.19.3.jar.sha1"]
                = LoaderSha1 + "  fabric-loader-0.19.3.jar",
        };

        private readonly Dictionary<string, long> _size = new()
        {
            ["https://maven.fabricmc.net/org/ow2/asm/asm/9.10.1/asm-9.10.1.jar"] = 126151,
            ["https://maven.fabricmc.net/net/fabricmc/fabric-loader/0.19.3/fabric-loader-0.19.3.jar"]
                = 1600000,
        };

        public Task<string> GetStringAsync(string url, CancellationToken ct = default) =>
            url.EndsWith("/net.fabricmc.fabric-loader/0.19.3.json", StringComparison.Ordinal)
                ? Task.FromResult(FabricJson)
                : throw new InvalidOperationException($"unexpected GET {url}");

        public Task<string?> TryGetStringAsync(string url, CancellationToken ct = default) =>
            Task.FromResult(_sha1.GetValueOrDefault(url));

        public Task<long?> TryGetContentLengthAsync(string url, CancellationToken ct = default) =>
            Task.FromResult(_size.TryGetValue(url, out var s) ? s : (long?)null);
    }

    [Fact]
    public async Task Component_HashlessMavenLibraries_ResolvedFromSidecar()
    {
        var source = new MetaLauncherSource(new SidecarClient());

        var component = await source.GetComponentAsync("net.fabricmc.fabric-loader", "0.19.3");

        component.Should().NotBeNull();
        var libraries = component!.Fragment!.Libraries;

        var asm = libraries.Single(l => l.Name == "org.ow2.asm:asm:9.10.1");
        asm.Sha1.Should().Be(AsmSha1);
        asm.Size.Should().Be(126151);

        // The trailing filename after the digest in a real sidecar is ignored; the base URL with no
        // trailing slash must still address the jar path correctly.
        var loader = libraries.Single(l => l.Name == "net.fabricmc:fabric-loader:0.19.3");
        loader.Sha1.Should().Be(LoaderSha1);
        loader.Size.Should().Be(1600000);
    }

    [Fact]
    public async Task Component_NoSidecarPublished_LeavesLibraryUnpromised()
    {
        // A client that publishes no sidecars at all: resolution must leave the digest null rather
        // than invent one, so the consumer's own verification still decides.
        var source = new MetaLauncherSource(new EmptySidecarClient());

        var component = await source.GetComponentAsync("net.fabricmc.fabric-loader", "0.19.3");

        component!.Fragment!.Libraries.Should().OnlyContain(l => l.Sha1 == null);
    }

    private sealed class EmptySidecarClient : IMetaLauncherHttpClient
    {
        public Task<string> GetStringAsync(string url, CancellationToken ct = default) =>
            Task.FromResult(FabricJson);

        public Task<string?> TryGetStringAsync(string url, CancellationToken ct = default) =>
            Task.FromResult<string?>(null);

        public Task<long?> TryGetContentLengthAsync(string url, CancellationToken ct = default) =>
            Task.FromResult<long?>(null);
    }

    [Fact]
    public async Task Component_NoSidecarButArtifactServed_IsPromisedByHashingTheBytes()
    {
        // A repository that serves the jar but publishes no .sha1 (Forge's Maven does this for the
        // Scala modules a legacy Forge needs). The promise is derived by hashing the served bytes —
        // trust-on-first-use — so a strict installer can still verify every byte on install and on
        // every later launch.
        var client = new HashOnlyClient();
        var source = new MetaLauncherSource(client);

        var component = await source.GetComponentAsync("net.fabricmc.fabric-loader", "0.19.3");

        var asm = component!.Fragment!.Libraries.Single(l => l.Name == "org.ow2.asm:asm:9.10.1");
        asm.Sha1.Should().Be(HashOnlyClient.DerivedSha1);
        asm.Size.Should().Be(HashOnlyClient.DerivedSize);
    }

    /// <summary>Publishes no sidecars, but hashes any jar it is asked about — the trust-on-first-use
    /// path. The loader JSON still comes from <see cref="GetStringAsync"/>.</summary>
    private sealed class HashOnlyClient : IMetaLauncherHttpClient
    {
        public const string DerivedSha1 = "0123456789abcdef0123456789abcdef01234567";
        public const long DerivedSize = 424242;

        public Task<string> GetStringAsync(string url, CancellationToken ct = default) =>
            Task.FromResult(FabricJson);

        public Task<string?> TryGetStringAsync(string url, CancellationToken ct = default) =>
            Task.FromResult<string?>(null);

        public Task<long?> TryGetContentLengthAsync(string url, CancellationToken ct = default) =>
            Task.FromResult<long?>(null);

        public Task<(string Sha1, long Size)?> TryHashContentAsync(
            string url, CancellationToken ct = default) =>
            url.EndsWith("/asm-9.10.1.jar", StringComparison.Ordinal)
                ? Task.FromResult<(string, long)?>((DerivedSha1, DerivedSize))
                : Task.FromResult<(string, long)?>(null);
    }
}
