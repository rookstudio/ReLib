using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Resolution.SourceAggregation;

namespace ReLib.Meta.Resolution.Tests;

/// <summary>
/// The metadata disk cache. Three properties matter more than hit rate:
/// a cached component must come back <em>identical</em> (a lossy round-trip means the second
/// launch differs from the first), a stale entry must be preferred over a failed launch when the
/// source is unreachable, and remote-supplied uids and versions must never steer a write outside
/// the cache directory.
/// </summary>
public sealed class CachingMetaSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "relib-cache-tests", Guid.NewGuid().ToString("N"));

    private string CacheDir => Path.Combine(_root, "cache");

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }

    // ===== Cache hits =====

    [Fact]
    public async Task Component_WithinItsLifetime_IsServedFromDiskWithoutAskingTheSourceAgain()
    {
        var source = new CountingSource();
        source.Add(Simple());
        var cache = new CachingMetaSource(source, CacheDir);

        var first = await cache.GetComponentAsync("net.minecraft", "1.20.4");
        var second = await cache.GetComponentAsync("net.minecraft", "1.20.4");

        first.Should().NotBeNull();
        second.Should().NotBeNull();
        source.ComponentCalls.Should().Be(1, "the second call must be served from disk");
    }

    [Fact]
    public async Task Index_WithinItsLifetime_IsServedFromDiskWithoutAskingTheSourceAgain()
    {
        var source = new CountingSource();
        source.Add(Simple());
        var cache = new CachingMetaSource(source, CacheDir);

        await cache.GetIndexAsync();
        var second = await cache.GetIndexAsync();

        second.Should().HaveCount(1);
        source.IndexCalls.Should().Be(1, "the index was cached and is still fresh");
    }

    [Fact]
    public async Task Component_PastItsLifetime_IsRevalidatedAgainstTheSource()
    {
        var source = new CountingSource();
        source.Add(Simple());
        var cache = new CachingMetaSource(source, CacheDir, componentLifetime: TimeSpan.Zero);

        await cache.GetComponentAsync("net.minecraft", "1.20.4");
        await cache.GetComponentAsync("net.minecraft", "1.20.4");

        source.ComponentCalls.Should().Be(2, "a zero lifetime means revalidate every time");
    }

    // ===== Round-trip fidelity =====

    [Fact]
    public async Task Component_ServedFromCache_IsIdenticalToTheOneTheSourceReturned()
    {
        // A field lost in serialization would make the first launch of a version behave
        // differently from every later one — the worst kind of caching bug, because it only
        // reproduces on a warm cache.
        var original = FullyPopulated();
        var source = new CountingSource();
        source.Add(original);
        var cache = new CachingMetaSource(source, CacheDir);

        var live = await cache.GetComponentAsync(original.Uid, original.Version);
        var fromDisk = await cache.GetComponentAsync(original.Uid, original.Version);

        source.ComponentCalls.Should().Be(1);
        live.Should().BeEquivalentTo(original);
        fromDisk.Should().BeEquivalentTo(original);
    }

    [Fact]
    public async Task Component_ServedFromCache_KeepsItsFormatVersion()
    {
        // SchemaVersion.Value has no setter: without an explicit converter it deserializes to 0,
        // a value the constructor itself rejects.
        var source = new CountingSource();
        source.Add(Simple() with { FormatVersion = 1 });
        var cache = new CachingMetaSource(source, CacheDir);

        await cache.GetComponentAsync("net.minecraft", "1.20.4");
        var fromDisk = await cache.GetComponentAsync("net.minecraft", "1.20.4");

        fromDisk!.FormatVersion.Value.Should().Be(1);
    }

    // ===== Stale beats nothing =====

    [Fact]
    public async Task Component_WhenTheSourceIsUnreachable_IsServedStaleRatherThanFailing()
    {
        var source = new CountingSource();
        source.Add(Simple());
        var cache = new CachingMetaSource(source, CacheDir, componentLifetime: TimeSpan.Zero);

        await cache.GetComponentAsync("net.minecraft", "1.20.4");
        source.Fail = true;

        var offline = await cache.GetComponentAsync("net.minecraft", "1.20.4");

        offline.Should().NotBeNull("an installed instance must stay launchable with no network");
        offline!.Uid.Should().Be("net.minecraft");
    }

    [Fact]
    public async Task Index_WhenTheSourceIsUnreachable_IsServedStaleRatherThanFailing()
    {
        var source = new CountingSource();
        source.Add(Simple());
        var cache = new CachingMetaSource(source, CacheDir, indexLifetime: TimeSpan.Zero);

        await cache.GetIndexAsync();
        source.Fail = true;

        var offline = await cache.GetIndexAsync();

        offline.Should().HaveCount(1, "every resolve calls GetIndexAsync — a hard failure here is fatal");
    }

    [Fact]
    public async Task Component_WhenTheSourceStopsPublishingIt_IsServedStale()
    {
        var source = new CountingSource();
        source.Add(Simple());
        var cache = new CachingMetaSource(source, CacheDir, componentLifetime: TimeSpan.Zero);

        await cache.GetComponentAsync("net.minecraft", "1.20.4");
        source.Clear();

        var pruned = await cache.GetComponentAsync("net.minecraft", "1.20.4");

        pruned.Should().NotBeNull("a pruned index must not un-install a working version");
    }

    [Fact]
    public async Task Component_WhenTheSourceFailsWithNothingCached_PropagatesTheFailure()
    {
        var source = new CountingSource { Fail = true };
        var cache = new CachingMetaSource(source, CacheDir);

        var act = () => cache.GetComponentAsync("net.minecraft", "1.20.4");

        await act.Should().ThrowAsync<MetaSourceUnavailableException>();
    }

    [Fact]
    public async Task Index_WhenTheSourceFailsWithNothingCached_PropagatesTheFailure()
    {
        var source = new CountingSource { Fail = true };
        var cache = new CachingMetaSource(source, CacheDir);

        var act = () => cache.GetIndexAsync();

        await act.Should().ThrowAsync<MetaSourceUnavailableException>();
    }

    [Fact]
    public async Task Component_WithACorruptCacheFile_IsRefetchedFromTheSource()
    {
        var source = new CountingSource();
        source.Add(Simple());
        var cache = new CachingMetaSource(source, CacheDir);

        await cache.GetComponentAsync("net.minecraft", "1.20.4");
        // The cache lives under a per-generation segment, so find the file the write actually made
        // rather than assume its path.
        var file = Directory.EnumerateFiles(CacheDir, "1.20.4.json", SearchOption.AllDirectories)
            .Single();
        await File.WriteAllTextAsync(file, "{ this is not json");

        var recovered = await cache.GetComponentAsync("net.minecraft", "1.20.4");

        recovered.Should().NotBeNull();
        source.ComponentCalls.Should().Be(2, "an unparseable entry is a cache miss, not an error");
    }

    [Fact]
    public async Task Component_FromAnOlderCacheLayout_IsNotServedStale()
    {
        // A cache entry a previous build wrote at the unversioned path — before a resolution change
        // (such as reading a library's .sha1 sidecar) altered what the same uid+version resolves to
        // — must not shadow a fresh resolve. Otherwise the fix would take a component lifetime (30
        // days) to reach anyone with a warm cache.
        var source = new CountingSource();
        source.Add(Simple());
        var legacy = Path.Combine(CacheDir, "net.minecraft", "1.20.4.json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);
        await File.WriteAllTextAsync(legacy, "{}");
        var cache = new CachingMetaSource(source, CacheDir);

        var got = await cache.GetComponentAsync("net.minecraft", "1.20.4");

        got.Should().NotBeNull();
        source.ComponentCalls.Should().Be(1, "an entry from an older cache layout is ignored");
    }

    // ===== Confinement =====

    [Theory]
    [InlineData("../../escape", "1")]
    [InlineData("net.minecraft", "../../escape")]
    [InlineData("..", "1")]
    [InlineData("net/minecraft", "1")]
    [InlineData("net.minecraft", "1/../../2")]
    public async Task Component_WithATraversalIdentifier_WritesNothingAndIsNotCached(string uid, string version)
    {
        // Both identifiers reach here from remote metadata: the index supplies versions and a
        // component's `requires` list supplies uids. Neither may steer a file write.
        var source = new CountingSource();
        source.Add(Simple() with { Uid = uid, Version = version });

        // Nested deliberately: a successful `../../` escape from here still lands under _root,
        // so "no files anywhere under _root" is an assertion that can actually fail.
        var cache = new CachingMetaSource(source, Path.Combine(_root, "a", "b", "cache"));

        var first = await cache.GetComponentAsync(uid, version);
        var second = await cache.GetComponentAsync(uid, version);

        first.Should().NotBeNull("refusing to cache must not refuse to resolve");
        second.Should().NotBeNull();
        source.ComponentCalls.Should().Be(2, "an unsafe identifier is never cached");
        var written = Directory.Exists(_root)
            ? Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).ToList()
            : [];
        written.Should().BeEmpty("an unsafe identifier must not steer a write anywhere");
    }

    [Fact]
    public async Task Cache_AfterAWrite_LeavesNoTemporaryFilesBehind()
    {
        var source = new CountingSource();
        source.Add(Simple());
        var cache = new CachingMetaSource(source, CacheDir);

        await cache.GetIndexAsync();
        await cache.GetComponentAsync("net.minecraft", "1.20.4");

        Directory.EnumerateFiles(CacheDir, "*.tmp", SearchOption.AllDirectories)
            .Should().BeEmpty("entries are moved into place, not written in place");
    }

    // ===== Fixtures =====

    private static MetaComponent Simple() => new()
    {
        Uid = "net.minecraft",
        Version = "1.20.4",
        Kind = ComponentKind.Game,
        Name = "Minecraft",
    };

    /// <summary>Every property set to a distinctive non-default value, so the round-trip test
    /// fails if any field stops surviving serialization.</summary>
    private static MetaComponent FullyPopulated() => new()
    {
        Uid = "net.minecraftforge",
        Version = "47.3.0",
        Kind = ComponentKind.Loader,
        Name = "Forge",
        FormatVersion = 1,
        Order = 5,
        Requires = [new MetaRequirement
        {
            Uid = "net.minecraft",
            ExactVersion = "1.20.1",
            Suggests = "1.20.1",
            Compatible = "[1.20,1.20.1]",
            Recommends = "1.20.1",
        }],
        Recommends = [new MetaRequirement { Uid = "org.lwjgl3", Suggests = "3.3.3" }],
        AutoResolve = [new MetaComponentRef
        {
            Uid = "org.lwjgl3",
            Version = "3.3.3",
            Name = "LWJGL 3",
            Kind = ComponentKind.Patch,
            ReleaseType = "release",
            ReleaseTime = "2023-01-01T00:00:00Z",
            Recommended = true,
            McVersion = "1.20.1",
            McVersionRange = "[1.20,1.20.1]",
            Sha256 = new string('c', 64),
        }],
        Traits = ["FirstThreadOnMacOS", "XR:Initial"],
        JavaRequirement = new JavaRequirement
        {
            MajorVersions = [17, 21],
            ComponentName = "java-runtime-gamma",
        },
        AssetIndex = new AssetEntry
        {
            Id = "12",
            Sha1 = new string('a', 40),
            Size = 4096,
            TotalSize = 123_456_789,
            Url = "https://example.invalid/12.json",
        },
        MainJarUrl = "https://example.invalid/client.jar",
        MainJarSha1 = new string('b', 40),
        MainJarSize = 25_000_000,
        ReleaseTime = "2024-01-01T00:00:00Z",
        ReleaseType = "release",
        Fragment = new LaunchFragment
        {
            MainClass = "cpw.mods.bootstraplauncher.BootstrapLauncher",
            Tier = LaunchTier.ModLauncher,
            LegacyArguments = "--username ${auth_player_name}",
            GameArguments = [new RuledArgument
            {
                Values = ["--width", "800"],
                Rules = [new LaunchRule
                {
                    Action = "allow",
                    OsName = "windows",
                    OsVersion = @"^10\.",
                    OsArch = "x64",
                    Features = new Dictionary<string, bool> { ["has_custom_resolution"] = true },
                }],
            }],
            JvmArguments = [new RuledArgument { Values = ["-XstartOnFirstThread"] }],
            Libraries = [new LibraryEntry
            {
                Name = "org.lwjgl:lwjgl:3.3.3",
                Url = "https://example.invalid/lwjgl.jar",
                MavenBaseUrl = "https://maven.example.invalid/",
                FallbackBaseUrls = ["https://mirror.example.invalid/"],
                Sha1 = new string('d', 40),
                Sha256 = new string('e', 64),
                Size = 1024,
                Natives = new NativeLibrarySpec
                {
                    Natives = new Dictionary<string, string> { ["linux"] = "natives-linux" },
                },
                Rules = [new LaunchRule { Action = "disallow", OsName = "osx" }],
                ExtractExcludes = ["META-INF/"],
                Classifiers = new Dictionary<string, ClassifierEntry>
                {
                    ["natives-linux"] = new()
                    {
                        Url = "https://example.invalid/natives.jar",
                        Sha1 = new string('f', 40),
                        Path = "org/lwjgl/natives.jar",
                        Size = 2048,
                    },
                },
            }],
            InstallerLibraries = [LibraryEntry.FromMavenCoordinate("net.minecraftforge:installertools:1.3.0")],
            ModuleLibraries = [LibraryEntry.FromDirectUrl("cpw.mods:securejarhandler:2.1.10", "https://example.invalid/sjh.jar")],
            Tweakers = ["net.minecraftforge.fml.common.launcher.FMLTweaker"],
            Agents = ["net.neoforged:accesstransformers:8.0.0"],
            LaunchTarget = "forgeclient",
        },
    };

    /// <summary>Counts calls and can be switched to "unreachable" mid-test.</summary>
    private sealed class CountingSource : IMetaSource
    {
        private readonly Dictionary<(string, string), MetaComponent> _components = new();

        public int IndexCalls { get; private set; }

        public int ComponentCalls { get; private set; }

        public bool Fail { get; set; }

        public void Add(MetaComponent component) => _components[(component.Uid, component.Version)] = component;

        public void Clear() => _components.Clear();

        public Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
        {
            IndexCalls++;
            if (Fail) throw Unavailable("index");

            var refs = _components.Values
                .Select(c => new MetaComponentRef { Uid = c.Uid, Version = c.Version, Kind = c.Kind })
                .ToList();
            return Task.FromResult<IReadOnlyList<MetaComponentRef>>(refs.AsReadOnly());
        }

        public Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
        {
            ComponentCalls++;
            if (Fail) throw Unavailable(uid);

            _components.TryGetValue((uid, version), out var component);
            return Task.FromResult(component);
        }

        private static MetaSourceUnavailableException Unavailable(string uid) =>
            new(uid, "offline", new HttpRequestException("no network"));
    }
}
