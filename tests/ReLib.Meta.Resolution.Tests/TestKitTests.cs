using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.TestKit.Builders;
using ReLib.TestKit.Fakes;

namespace ReLib.Meta.Resolution.Tests;

public class TestKitTests
{
    [Fact]
    public void MetaComponentBuilder_DefaultValues_Ok()
    {
        var c = new MetaComponentBuilder().Build();

        c.Uid.Should().Be("test.uid");
        c.Version.Should().Be("1.0.0");
        c.Kind.Should().Be(ComponentKind.Loader);
        c.Name.Should().Be("Test");
        c.Fragment.Should().NotBeNull();
    }

    [Fact]
    public void MetaComponentBuilder_WithUidVersion_UidVersionSet()
    {
        var c = new MetaComponentBuilder()
            .WithUid("net.minecraft")
            .WithVersion("1.20.4")
            .Build();

        c.Uid.Should().Be("net.minecraft");
        c.Version.Should().Be("1.20.4");
    }

    [Fact]
    public void MetaComponentBuilder_BuildTwice_Independent()
    {
        var builder = new MetaComponentBuilder().WithUid("test.uid");
        var c1 = builder.Build();
        var c2 = builder.Build();
        c1.Uid.Should().Be("test.uid");
        c2.Uid.Should().Be("test.uid");
        // After modifying builder, new build differs but old one unchanged
        var c3 = builder.WithUid("other.uid").Build();
        c3.Uid.Should().Be("other.uid");
        c1.Uid.Should().Be("test.uid");
    }

    [Fact]
    public void MetaComponentBuilder_WithFields_FragmentHasValues()
    {
        var c = new MetaComponentBuilder()
            .WithMainClass("net.minecraft.client.main.Main")
            .WithLegacyArguments("--username ${auth_player_name}")
            .WithGameArguments("--quickPlay")
            .WithJvmArguments("-Xmx2G")
            .WithLibraries(LibraryEntry.FromDirectUrl("test:lib:1.0", "https://example.com/lib.jar"))
            .WithTweakers("fmlloader")
            .WithAgents("agent.jar")
            .WithLaunchTarget("forgeclient")
            .Build();

        c.Fragment.Should().NotBeNull();
        c.Fragment!.MainClass.Should().Be("net.minecraft.client.main.Main");
        c.Fragment.LegacyArguments.Should().Be("--username ${auth_player_name}");
        c.Fragment.GameArguments.Should().Contain(a => a.Values.Contains("--quickPlay"));
        c.Fragment.JvmArguments.Should().Contain(a => a.Values.Contains("-Xmx2G"));
        c.Fragment.Libraries.Should().HaveCount(1);
        c.Fragment.Tweakers.Should().Contain("fmlloader");
        c.Fragment.Agents.Should().Contain("agent.jar");
        c.Fragment.LaunchTarget.Should().Be("forgeclient");
    }

    [Fact]
    public void LaunchProfileBuilder_Default_HasDefaults()
    {
        var p = new LaunchProfileBuilder().Build();

        p.MainClass.Should().Be("net.minecraft.client.main.Main");
        p.GameArguments.Should().BeEmpty();
        p.JvmArguments.Should().BeEmpty();
        p.Libraries.Should().BeEmpty();
    }

    [Fact]
    public async Task InMemoryMetaSource_Add_GetComponent_ReturnsComponent()
    {
        var source = new InMemoryMetaSource();
        var component = new MetaComponentBuilder()
            .WithUid("net.minecraft")
            .WithVersion("1.20.4")
            .Build();

        source.Add(component);

        var result = await source.GetComponentAsync("net.minecraft", "1.20.4");
        result.Should().NotBeNull();
        result!.Uid.Should().Be("net.minecraft");
        result.Version.Should().Be("1.20.4");
    }

    [Fact]
    public async Task InMemoryMetaSource_Missing_ReturnsNull()
    {
        var source = new InMemoryMetaSource();

        var result = await source.GetComponentAsync("nonexistent", "1.0");

        result.Should().BeNull();
    }

    [Fact]
    public async Task InMemoryMetaSource_GetIndex_ReturnsAll()
    {
        var source = new InMemoryMetaSource();
        source.Add(new MetaComponentBuilder().WithUid("a").WithVersion("1").Build());
        source.Add(new MetaComponentBuilder().WithUid("b").WithVersion("2").Build());

        var index = await source.GetIndexAsync();

        index.Should().HaveCount(2);
        index.Should().Contain(r => r.Uid == "a" && r.Version == "1");
        index.Should().Contain(r => r.Uid == "b" && r.Version == "2");
    }
}
