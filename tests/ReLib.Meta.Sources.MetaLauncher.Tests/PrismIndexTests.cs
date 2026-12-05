using System.Net;
using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Sources.MetaLauncher.Client;

namespace ReLib.Meta.Sources.MetaLauncher.Tests;

public class PrismIndexTests
{
    private sealed class FixtureClient : IMetaLauncherHttpClient
    {
        private readonly string _base = Path.Combine(AppContext.BaseDirectory, "Fixtures", "prism");
        public int Calls { get; private set; }

        public Task<string> GetStringAsync(string url, CancellationToken ct = default)
        {
            Calls++;
            // {base}/index.json → the global index fixture; {base}/{uid}/index.json → per-uid fixture.
            var tail = url[(url.LastIndexOf("/v1/", StringComparison.Ordinal) + 4)..];
            var path = Path.Combine(_base, tail);
            if (!File.Exists(path))
                throw new HttpRequestException("Not Found", null, HttpStatusCode.NotFound);
            return Task.FromResult(File.ReadAllText(path));
        }
    }

    [Fact]
    public async Task GetIndex_ReturnsUnionOfPerUidIndexes_WithKinds()
    {
        var source = new MetaLauncherSource(new FixtureClient());

        var index = await source.GetIndexAsync();

        var minecraft = index.Where(r => r.Uid == "net.minecraft").ToList();
        minecraft.Should().NotBeEmpty();
        minecraft.Select(r => r.Version).Should().Contain(["1.20.4", "1.7.10", "24w14a"]);
        minecraft.Should().OnlyContain(r => r.Kind == ComponentKind.Game);
        // The recommended flag tracks the live upstream index — assert the mapping
        // reads it structurally rather than pinning one version. At least one release
        // is recommended; 1.20.4 is a release with a release time.
        minecraft.Should().Contain(r => r.Recommended);
        var v1204 = minecraft.Single(r => r.Version == "1.20.4");
        v1204.ReleaseType.Should().Be("release");
        v1204.ReleaseTime.Should().NotBeNull();

        var forge = index.Single(r => r.Uid == "net.minecraftforge" && r.Version == "47.3.0");
        forge.Kind.Should().Be(ComponentKind.Loader);
        // Loader index entries carry their target Minecraft version (requires[].equals on net.minecraft).
        forge.McVersion.Should().Be("1.20.1");
        forge.McVersionRange.Should().BeNull();
        // Game components have no net.minecraft requirement — no constraint surfaces.
        v1204.McVersion.Should().BeNull();
        index.Where(r => r.Uid == "net.minecraftforge").Should().Contain(r => r.Recommended);

        var lwjgl = index.Single(r => r.Uid == "org.lwjgl3" && r.Version == "3.3.2");
        lwjgl.Kind.Should().Be(ComponentKind.Patch);

        // Every kind the uid table maps has to survive enumeration, not just Game/Loader/Patch.
        index.Where(r => r.Uid == "net.neoforged").Should().NotBeEmpty()
            .And.OnlyContain(r => r.Kind == ComponentKind.Loader);
        index.Where(r => r.Uid == "com.mumfrey.liteloader").Should().NotBeEmpty()
            .And.OnlyContain(r => r.Kind == ComponentKind.Loader);
        index.Where(r => r.Uid == "net.minecraft.java").Should().NotBeEmpty()
            .And.OnlyContain(r => r.Kind == ComponentKind.JavaRuntime);
        index.Where(r => r.Uid == "net.adoptium.java").Should().NotBeEmpty()
            .And.OnlyContain(r => r.Kind == ComponentKind.JavaRuntime);
    }

    [Fact]
    public async Task GetIndex_SkipsUidsMissingFromRepository_WithoutFailing()
    {
        // The global index fixture lists 13 uids and this repository mirrors 11 of them. The two
        // it deliberately does not mirror are skipped as absent rather than failing the whole
        // enumeration: net.fabricmc.intermediary (a real Prism uid) and by.ely.authlib (published
        // only by the Ely.by-enabled fork). The index is the repository's own list, so a uid it
        // advertises without shipping files for must not break the union.
        var source = new MetaLauncherSource(new FixtureClient());

        var index = await source.GetIndexAsync();

        var uids = index.Select(r => r.Uid).Distinct().ToList();
        uids.Should().NotContain("net.fabricmc.intermediary");
        uids.Should().NotContain("by.ely.authlib");

        // Pinned as a set, not a subset: a uid silently dropped from the union is the failure this
        // test exists to catch, and a subset assertion would not notice it.
        uids.Should().BeEquivalentTo([
            "net.minecraft", "net.minecraftforge", "net.neoforged", "net.fabricmc.fabric-loader",
            "org.quiltmc.quilt-loader", "com.mumfrey.liteloader", "net.minecraft.java",
            "com.azul.java", "net.adoptium.java", "org.lwjgl", "org.lwjgl3",
        ]);
    }

    [Fact]
    public async Task GetIndex_CachesPerUid_AcrossCalls()
    {
        var client = new FixtureClient();
        var source = new MetaLauncherSource(client);

        var first = await source.GetIndexAsync();
        var firstCalls = client.Calls;
        first.Should().NotBeEmpty();

        var second = await source.GetIndexAsync();

        second.Should().BeEquivalentTo(first);
        client.Calls.Should().Be(firstCalls); // No re-fetch, including 404s
    }

    [Fact]
    public async Task GetComponent_NotFound_ReturnsNull()
    {
        var source = new MetaLauncherSource(new FixtureClient());

        var component = await source.GetComponentAsync("net.minecraft", "0.0.0-does-not-exist");

        component.Should().BeNull();
    }

    [Fact]
    public async Task GetIndex_MalformedGlobalIndex_ThrowsTypedParseFailure()
    {
        var source = new MetaLauncherSource(new MalformedClient());

        var act = () => source.GetIndexAsync();

        await act.Should().ThrowAsync<ReLib.Meta.Abstractions.Sourcing.MalformedResponseException>();
    }

    [Fact]
    public async Task GetIndex_FetchFailure_Propagates()
    {
        var failing = new ThrowingClient();
        var source = new MetaLauncherSource(failing);

        var act = () => source.GetIndexAsync();

        await act.Should().ThrowAsync<HttpRequestException>();
    }

    private sealed class MalformedClient : IMetaLauncherHttpClient
    {
        public Task<string> GetStringAsync(string url, CancellationToken ct = default)
            => Task.FromResult("{\"packages\":");
    }

    private sealed class ThrowingClient : IMetaLauncherHttpClient
    {
        public Task<string> GetStringAsync(string url, CancellationToken ct = default)
            => throw new HttpRequestException("Connection reset");
    }
}
