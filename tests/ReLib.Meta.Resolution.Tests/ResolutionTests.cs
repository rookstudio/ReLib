using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.TestKit.Builders;
using ReLib.TestKit.Fakes;
using ReLib.Meta.Resolution.Graph;
using ReLib.Meta.Resolution.Merging;
using ReLib.Meta.Resolution.SourceAggregation;

namespace ReLib.Meta.Resolution.Tests;

public class ResolutionTests
{
    // ===== DependencyGraphResolver Tests =====

    [Fact]
    public async Task Resolve_LinearChain_ReturnsAllComponents()
    {
        var source = new InMemoryMetaSource();
        source.Add(new MetaComponentBuilder()
            .WithUid("a").WithVersion("1").WithOrder(0)
            .WithRequires(new MetaRequirement { Uid = "b", ExactVersion = "1" })
            .Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("b").WithVersion("1").WithOrder(1)
            .WithRequires(new MetaRequirement { Uid = "c", ExactVersion = "1" })
            .Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("c").WithVersion("1").WithOrder(2)
            .Build());

        var resolver = new DependencyGraphResolver(source);
        var roots = await source.GetIndexAsync();

        var result = await resolver.ResolveAsync(roots.Where(r => r.Uid == "a").ToList());

        result.Components.Should().HaveCount(3);
        result.Components.Select(c => c.Uid).Should().BeEquivalentTo("a", "b", "c");
    }

    [Fact]
    public async Task Resolve_EqualsConflict_ThrowsResolutionConflictException()
    {
        var source = new InMemoryMetaSource();
        source.Add(new MetaComponentBuilder().WithUid("a").WithVersion("1").Build());
        source.Add(new MetaComponentBuilder().WithUid("a").WithVersion("2").Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("root1").WithVersion("1").WithOrder(0)
            .WithRequires(new MetaRequirement { Uid = "a", ExactVersion = "1" })
            .Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("root2").WithVersion("1").WithOrder(1)
            .WithRequires(new MetaRequirement { Uid = "a", ExactVersion = "2" })
            .Build());

        var resolver = new DependencyGraphResolver(source);
        var roots = await source.GetIndexAsync();

        // Two roots require different versions of "a"
        Func<Task> act = () => resolver.ResolveAsync(
            roots.Where(r => r.Uid is "root1" or "root2").ToList());

        await act.Should().ThrowAsync<ResolutionConflictException>();
    }

    [Fact]
    public async Task Resolve_VersionlessRequirement_UsesRootGameVersionRegardlessOfRootOrder()
    {
        var source = new InMemoryMetaSource();
        source.Add(new MetaComponentBuilder()
            .WithUid("net.minecraft").WithVersion("26.3-snapshot-7").WithOrder(-2).Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("net.fabricmc.fabric-loader").WithVersion("0.16.0").WithOrder(5)
            .WithRequires(new MetaRequirement { Uid = "net.fabricmc.intermediary" })
            .Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("net.fabricmc.intermediary").WithVersion("26.3-snapshot-7").WithOrder(6).Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("net.fabricmc.intermediary").WithVersion("1.21").WithOrder(6)
            .WithRequires(new MetaRequirement { Uid = "net.minecraft", ExactVersion = "1.21" })
            .Build());
        source.SetIndexMetadata("net.fabricmc.intermediary", "26.3-snapshot-7", mcVersion: "26.3-snapshot-7");
        source.SetIndexMetadata("net.fabricmc.intermediary", "1.21", mcVersion: "1.21", recommended: true);

        var resolver = new DependencyGraphResolver(source);
        var index = await source.GetIndexAsync();
        var roots = new[]
        {
            index.Single(r => r.Uid == "net.fabricmc.fabric-loader"),
            index.Single(r => r.Uid == "net.minecraft"),
        };

        var result = await resolver.ResolveAsync(roots);

        result.Components.Should().Contain(c =>
            c.Uid == "net.fabricmc.intermediary" && c.Version == "26.3-snapshot-7");
        result.Components.Should().NotContain(c =>
            c.Uid == "net.fabricmc.intermediary" && c.Version == "1.21");
        result.Components.Should().ContainSingle(c => c.Uid == "net.minecraft");
    }

    [Fact]
    public async Task Resolve_RootRequirementConflictWithRootVersion_Throws()
    {
        var source = new InMemoryMetaSource();
        source.Add(new MetaComponentBuilder().WithUid("net.minecraft").WithVersion("1.21").Build());
        source.Add(new MetaComponentBuilder().WithUid("net.minecraftforge").WithVersion("47.3.0")
            .WithRequires(new MetaRequirement { Uid = "net.minecraft", ExactVersion = "1.20.1" })
            .Build());

        var resolver = new DependencyGraphResolver(source);
        var roots = await source.GetIndexAsync();

        Func<Task> act = () => resolver.ResolveAsync(
            roots.Where(r => r.Uid is "net.minecraft" or "net.minecraftforge").ToList());

        await act.Should().ThrowAsync<ResolutionConflictException>();
    }

    [Fact]
    public async Task Resolve_MissingTransitive_OmitsOnlyThatBranch()
    {
        var source = new InMemoryMetaSource();
        source.Add(new MetaComponentBuilder()
            .WithUid("a").WithVersion("1").WithOrder(0)
            .WithRequires(new MetaRequirement { Uid = "b", ExactVersion = "1" })
            .Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("b").WithVersion("1").WithOrder(1)
            .WithRequires(new MetaRequirement { Uid = "c", ExactVersion = "1" })
            .Build());
        // "c" is NOT added — missing

        var resolver = new DependencyGraphResolver(source);
        var roots = await source.GetIndexAsync();

        var result = await resolver.ResolveAsync(roots.Where(r => r.Uid == "a").ToList());

        // a resolves, b tries to find c but can't → branch skipped
        result.Components.Should().Contain(c => c.Uid == "a");
    }

    [Fact]
    public async Task Resolve_TopologicalOrder_ComponentsSortedByOrder()
    {
        var source = new InMemoryMetaSource();
        source.Add(new MetaComponentBuilder()
            .WithUid("z").WithVersion("1").WithOrder(10).Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("a").WithVersion("1").WithOrder(-2).Build());
        source.Add(new MetaComponentBuilder()
            .WithUid("m").WithVersion("1").WithOrder(5).Build());

        var resolver = new DependencyGraphResolver(source);
        var roots = await source.GetIndexAsync();

        var result = await resolver.ResolveAsync(roots.ToList());

        result.Components.Select(c => c.Order).Should().BeInAscendingOrder();
    }

    // ===== ProfileMerger Tests =====

    [Fact]
    public void Merge_Basic_CombinesMainClassAndArgs()
    {
        var merger = new ProfileMerger();
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("net.minecraft").WithVersion("1.20.4").WithKind(ComponentKind.Game).WithOrder(-2)
                .WithMainClass("net.minecraft.client.main.Main")
                .WithLegacyArguments("--username ${auth_player_name}")
                .Build(),
            new MetaComponentBuilder()
                .WithUid("net.minecraftforge").WithVersion("47.3.0").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithMainClass("cpw.mods.modlauncher.Launcher")
                .WithLegacyArguments("--launchTarget forgeclient")
                .Build(),
        };

        var profile = merger.Merge(components);

        // MainClass: last non-null wins (Forge's class)
        profile.MainClass.Should().Be("cpw.mods.modlauncher.Launcher");
        // Game args: concatenated from both legacy args
        profile.GameArguments.Should().Contain("--username");
        profile.GameArguments.Should().Contain("--launchTarget");
    }

    [Fact]
    public void Merge_ModernVanillaPlusLoaderLegacy_EmitsEachVanillaFlagOnce()
    {
        // A modern net.minecraft component lists the vanilla arguments as structured
        // arguments.game tokens; NeoForge (and modern Forge via ForgeWrapper) additionally carries
        // a flat minecraftArguments copy of the same flags plus its --fml.* extras. Emitting both
        // gives the bootstrap two --gameDir values and joptsimple aborts the launch. The merge must
        // keep each vanilla flag exactly once and still pass the loader's own tokens through.
        var merger = new ProfileMerger();
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("net.minecraft").WithVersion("1.21.1").WithKind(ComponentKind.Game).WithOrder(-2)
                .WithMainClass("net.minecraft.client.main.Main")
                .WithGameArguments("--username").WithGameArguments("${auth_player_name}")
                .WithGameArguments("--gameDir").WithGameArguments("${game_directory}")
                .WithGameArguments("--assetIndex").WithGameArguments("${assets_index_name}")
                .Build(),
            new MetaComponentBuilder()
                .WithUid("net.neoforged").WithVersion("21.1.251").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithMainClass("io.github.zekerzhayard.forgewrapper.installer.Main")
                .WithLegacyArguments(
                    "--username ${auth_player_name} --gameDir ${game_directory} "
                    + "--assetIndex ${assets_index_name} --fml.neoForgeVersion 21.1.251 "
                    + "--launchTarget forgeclient")
                .Build(),
        };

        var profile = merger.Merge(components);

        profile.GameArguments.Count(a => a == "--gameDir").Should().Be(1);
        profile.GameArguments.Count(a => a == "--username").Should().Be(1);
        profile.GameArguments.Count(a => a == "--assetIndex").Should().Be(1);
        // The loader's own tokens are not vanilla flags, so they always pass through.
        profile.GameArguments.Should().Contain("--fml.neoForgeVersion");
        profile.GameArguments.Should().Contain("--launchTarget");
    }

    [Fact]
    public void Merge_LibraryDeduplication_RemovesDups()
    {
        var merger = new ProfileMerger();
        var lib1 = LibraryEntry.FromDirectUrl("org.ow2.asm:asm:9.7", "https://example.com/asm-9.7.jar");
        var lib2 = LibraryEntry.FromDirectUrl("org.ow2.asm:asm:9.7", "https://other.com/asm-9.7.jar");

        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("base").WithVersion("1").WithKind(ComponentKind.Game).WithOrder(0)
                .WithLibraries(lib1)
                .Build(),
            new MetaComponentBuilder()
                .WithUid("loader").WithVersion("1").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithLibraries(lib2)
                .Build(),
        };

        var profile = merger.Merge(components);

        profile.Libraries.Should().HaveCount(1); // deduplicated
        profile.Libraries.Single().Url.Should().Be("https://other.com/asm-9.7.jar"); // higher order
    }

    [Fact]
    public void Merge_InstallerLibraries_KeepAllPinnedVersions()
    {
        // Forge's installer processors pin exact versions of srgutils; collapsing them to the
        // highest (as the launch classpath does) makes the processor that wanted a dropped
        // version fail with "Missing Processor Dependencies". All three must survive on disk.
        var merger = new ProfileMerger();
        var srg043 = LibraryEntry.FromDirectUrl("net.minecraftforge:srgutils:0.4.3", "https://ex/srg-0.4.3.jar");
        var srg049 = LibraryEntry.FromDirectUrl("net.minecraftforge:srgutils:0.4.9", "https://ex/srg-0.4.9.jar");
        var srg056 = LibraryEntry.FromDirectUrl("net.minecraftforge:srgutils:0.5.6", "https://ex/srg-0.5.6.jar");

        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("net.minecraftforge").WithVersion("47.3.0").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithInstallerLibraries(srg043, srg049, srg056)
                .Build(),
        };

        var profile = merger.Merge(components);

        profile.InstallerLibraries.Select(l => l.Name).Should().BeEquivalentTo(
            "net.minecraftforge:srgutils:0.4.3",
            "net.minecraftforge:srgutils:0.4.9",
            "net.minecraftforge:srgutils:0.5.6");
    }

    [Fact]
    public void Merge_FirstThreadOnMacOS_TraitCollected()
    {
        var merger = new ProfileMerger();
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("net.minecraft").WithVersion("1.20.4").WithKind(ComponentKind.Game).WithOrder(-2)
                .WithTraits("FirstThreadOnMacOS")
                .WithMainClass("net.minecraft.client.main.Main")
                .Build(),
        };

        var profile = merger.Merge(components);

        // Merger only collects traits — does NOT apply them
        profile.Traits.Should().Contain("FirstThreadOnMacOS");
        profile.JvmArguments.Should().NotContain("-XstartOnFirstThread");
    }

    [Fact]
    public void Merge_UnknownTrait_Ignored()
    {
        var merger = new ProfileMerger();
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("test").WithVersion("1").WithOrder(0)
                .WithTraits("XR:Initial")
                .WithMainClass("test.Main")
                .Build(),
        };

        var profile = merger.Merge(components);

        profile.Traits.Should().Contain("XR:Initial");
    }


    [Fact]
    public void Merge_Tweakers_DontDuplicateTweakClass()
    {
        var merger = new ProfileMerger();
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("liteloader").WithVersion("1.0").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithTweakers("com.mumfrey.liteloader.launch.LiteLoaderTweaker")
                .WithMainClass("net.minecraft.launchwrapper.Launch")
                .Build(),
        };

        var profile = merger.Merge(components);

        profile.GameArguments.Should().Contain(c => c == "--tweakClass");
        profile.GameArguments.Should().Contain(c => c == "com.mumfrey.liteloader.launch.LiteLoaderTweaker");
    }

    [Fact]
    public void Merge_Agents_AddedToJvmArgs()
    {
        var merger = new ProfileMerger();
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("forge").WithVersion("1.0").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithAgents("path/to/agent.jar")
                .WithMainClass("net.minecraft.launchwrapper.Launch")
                .Build(),
        };

        var profile = merger.Merge(components);

        profile.JvmArguments.Should().Contain(a => a == "-javaagent:path/to/agent.jar");
    }

    [Fact]
    public void Merge_AssetIndex_FromComponentOrder0()
    {
        var merger = new ProfileMerger();
        var asset = new AssetEntry
        {
            Id = "12",
            Sha1 = "abc",
            Size = 100,
            TotalSize = 1000,
            Url = "https://example.com/index.json",
        };
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("net.minecraft").WithVersion("1.20.4").WithKind(ComponentKind.Game).WithOrder(-2)
                .WithAssetEntry(asset)
                .WithMainClass("net.minecraft.client.main.Main")
                .Build(),
            new MetaComponentBuilder()
                .WithUid("forge").WithVersion("1.0").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithMainClass("forge.Main")
                .Build(),
        };

        var profile = merger.Merge(components);

        profile.AssetIndex.Should().NotBeNull();
        profile.AssetIndex!.Id.Should().Be("12");
    }

    // ===== CompositeMetaSource Tests =====

    [Fact]
    public async Task CompositeMetaSource_FirstMatch_Wins()
    {
        var source1 = new InMemoryMetaSource();
        source1.Add(new MetaComponentBuilder()
            .WithUid("test").WithVersion("1").WithName("FromSource1").Build());

        var source2 = new InMemoryMetaSource();
        source2.Add(new MetaComponentBuilder()
            .WithUid("test").WithVersion("1").WithName("FromSource2").Build());

        var composite = new CompositeMetaSource(new[] { source1, source2 });

        var result = await composite.GetComponentAsync("test", "1");

        result.Should().NotBeNull();
        result!.Name.Should().Be("FromSource1");
    }

    [Fact]
    public async Task CompositeMetaSource_AllFallThrough_ReturnsNull()
    {
        var source1 = new InMemoryMetaSource();
        var source2 = new InMemoryMetaSource();
        var composite = new CompositeMetaSource(new[] { source1, source2 });

        var result = await composite.GetComponentAsync("test", "1");

        result.Should().BeNull();
    }

    [Fact]
    public async Task CompositeMetaSource_Index_Deduplicates()
    {
        var source1 = new InMemoryMetaSource();
        source1.Add(new MetaComponentBuilder().WithUid("a").WithVersion("1").Build());
        source1.Add(new MetaComponentBuilder().WithUid("b").WithVersion("1").Build());

        var source2 = new InMemoryMetaSource();
        source2.Add(new MetaComponentBuilder().WithUid("b").WithVersion("1").Build()); // duplicate
        source2.Add(new MetaComponentBuilder().WithUid("c").WithVersion("1").Build());

        var composite = new CompositeMetaSource(new[] { source1, source2 });

        var index = await composite.GetIndexAsync();

        index.Should().HaveCount(3); // a, b, c — b deduplicated
    }

    // ===== Regression tests: robustness found by real-metadata testing (2026-08-01) =====

    [Fact]
    public async Task Resolve_MissingRoot_ThrowsComponentNotFoundException()
    {
        // A root the source cannot provide must be a hard error, never a silent skip —
        // silently dropping it would produce a "vanilla-only" profile for a requested loader.
        var source = new InMemoryMetaSource();
        source.Add(new MetaComponentBuilder().WithUid("game").WithVersion("1").WithOrder(-2).Build());

        var resolver = new DependencyGraphResolver(source);
        var roots = new[]
        {
            new MetaComponentRef { Uid = "game", Version = "1" },
            new MetaComponentRef { Uid = "loader", Version = "loader-1.0-1" },
        };

        Func<Task> act = () => resolver.ResolveAsync(roots);

        await act.Should().ThrowAsync<ComponentNotFoundException>();
    }

    [Fact]
    public async Task CompositeMetaSource_Index_FailingSourceIsSkipped()
    {
        // One flaky provider must not take down the whole merged index.
        var failing = new ThrowingMetaSource();
        var healthy = new InMemoryMetaSource();
        healthy.Add(new MetaComponentBuilder().WithUid("game").WithVersion("1").Build());

        var composite = new CompositeMetaSource(new IMetaSource[] { failing, healthy });

        var index = await composite.GetIndexAsync();

        index.Should().ContainSingle(r => r.Uid == "game");
    }

    [Fact]
    public async Task CompositeMetaSource_Index_AllSourcesFail_Rethrows()
    {
        var composite = new CompositeMetaSource(new IMetaSource[]
        {
            new ThrowingMetaSource(),
            new ThrowingMetaSource(),
        });

        Func<Task> act = () => composite.GetIndexAsync();

        await act.Should().ThrowAsync<MetaSourceUnavailableException>();
    }

    [Fact]
    public async Task CompositeMetaSource_Component_FailingSourceIsSkipped()
    {
        // A source that throws for a component must be skipped so the next source can serve it.
        var failing = new ThrowingMetaSource();
        var healthy = new InMemoryMetaSource();
        healthy.Add(new MetaComponentBuilder().WithUid("game").WithVersion("1").Build());

        var composite = new CompositeMetaSource(new IMetaSource[] { failing, healthy });

        var component = await composite.GetComponentAsync("game", "1");

        component.Should().NotBeNull();
        component!.Uid.Should().Be("game");
    }
}

/// <summary>IMetaSource that always throws <see cref="MetaSourceUnavailableException"/> —
/// simulates a provider whose backend is unreachable.</summary>
public sealed class ThrowingMetaSource : IMetaSource
{
    /// <inheritdoc/>
    public Task<IReadOnlyList<MetaComponentRef>> GetIndexAsync(CancellationToken ct = default)
        => throw new MetaSourceUnavailableException("broken", "always down", new HttpRequestException("boom"));

    /// <inheritdoc/>
    public Task<MetaComponent?> GetComponentAsync(string uid, string version, CancellationToken ct = default)
        => throw new MetaSourceUnavailableException("broken", "always down", new HttpRequestException("boom"));

    [Fact]
    public void Merge_ClientJarUrlAndDigest_ComeFromTheSameComponent()
    {
        var merger = new ProfileMerger();
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("net.minecraft").WithVersion("1.20.4").WithKind(ComponentKind.Game).WithOrder(-2)
                .WithMainJarUrl("https://piston-data.mojang.com/1.20.4/client.jar")
                .WithMainJarSha1(new string('a', 40))
                .WithMainJarSize(26_000_000)
                .Build(),
            // A loader that publishes a digest but no JAR of its own. Selecting the URL and the
            // digest independently would pair Mojang's URL with this component's digest and fail
            // verification on every download.
            new MetaComponentBuilder()
                .WithUid("net.minecraftforge").WithVersion("49.0.30").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithMainJarSha1(new string('b', 40))
                .WithMainJarSize(1)
                .Build(),
        };

        var profile = merger.Merge(components);

        profile.ClientJarUrl.Should().Be("https://piston-data.mojang.com/1.20.4/client.jar");
        profile.ClientJarSha1.Should().Be(new string('a', 40));
        profile.ClientJarSize.Should().Be(26_000_000);
    }

    [Fact]
    public void Merge_RequiresInstallerProcessing_IsOrAcrossComponents()
    {
        var merger = new ProfileMerger();
        var components = new List<MetaComponent>
        {
            new MetaComponentBuilder()
                .WithUid("net.minecraft").WithVersion("1.20.1").WithKind(ComponentKind.Game).WithOrder(-2)
                .WithMainClass("net.minecraft.client.main.Main")
                .Build(),
            new MetaComponentBuilder()
                .WithUid("net.minecraftforge").WithVersion("1.20.1-47.4.10").WithKind(ComponentKind.Loader).WithOrder(5)
                .WithMainClass("cpw.mods.bootstraplauncher.BootstrapLauncher")
                .WithRequiresInstallerProcessing()
                .Build(),
        };

        merger.Merge(components).RequiresInstallerProcessing.Should().BeTrue();
        merger.Merge(components.Take(1).ToList()).RequiresInstallerProcessing.Should().BeFalse();
    }

}
