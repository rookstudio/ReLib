using FluentAssertions;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Abstractions.Versioning;

namespace ReLib.Meta.Abstractions.Tests;

public class AbstractionsTests
{
    [Fact]
    public void SchemaVersion_ValidValues_Ok()
    {
        var v1 = new SchemaVersion(1);
        v1.Value.Should().Be(1);

        var v2 = (SchemaVersion)100;
        v2.Value.Should().Be(100);

        SchemaVersion v3 = 5;
        v3.Value.Should().Be(5);
    }

    [Fact]
    public void SchemaVersion_InvalidValue_Throws()
    {
        Action act = () => new SchemaVersion(0);
        act.Should().Throw<ArgumentOutOfRangeException>();

        act = () => new SchemaVersion(-1);
        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void MetaComponent_Equality_SameFields_Equal()
    {
        var c1 = new MetaComponent
        {
            Uid = "net.minecraft",
            Version = "1.20.4",
            Kind = ComponentKind.Game,
            Name = "Minecraft",
        };
        var c2 = new MetaComponent
        {
            Uid = "net.minecraft",
            Version = "1.20.4",
            Kind = ComponentKind.Game,
            Name = "Minecraft",
        };

        c1.Should().Be(c2);
        c1.GetHashCode().Should().Be(c2.GetHashCode());
    }

    [Fact]
    public void LibraryEntry_FromDirectUrl_CreatesCorrectly()
    {
        var entry = LibraryEntry.FromDirectUrl(
            "com.example:lib:1.0",
            "https://example.com/lib.jar",
            sha1: "abc123",
            size: 1024);

        entry.Name.Should().Be("com.example:lib:1.0");
        entry.Url.Should().Be("https://example.com/lib.jar");
        entry.Sha1.Should().Be("abc123");
        entry.Size.Should().Be(1024);
        entry.MavenBaseUrl.Should().BeNull();
    }

    [Fact]
    public void LibraryEntry_FromMavenCoordinate_CreatesCorrectly()
    {
        var entry = LibraryEntry.FromMavenCoordinate(
            "net.minecraft:launchwrapper:1.12",
            mavenBaseUrl: "https://libraries.minecraft.net/");

        entry.Name.Should().Be("net.minecraft:launchwrapper:1.12");
        entry.MavenBaseUrl.Should().Be("https://libraries.minecraft.net/");
        entry.Url.Should().BeNull();
    }

    [Fact]
    public void MetaRequirement_SameId_Equal()
    {
        var r1 = new MetaRequirement { Uid = "net.minecraft" };
        var r2 = new MetaRequirement { Uid = "net.minecraft" };

        r1.Should().Be(r2);
        r1.GetHashCode().Should().Be(r2.GetHashCode());
    }

    [Fact]
    public void MetaSourceException_Hierarchy_CorrectBase()
    {
        var notFound = new ComponentNotFoundException("test.uid", "1.0");
        var unavailable = new MetaSourceUnavailableException(
            "test.uid", "timeout", new TimeoutException());
        var malformed = new MalformedResponseException(
            "TestSource", "invalid json", new FormatException());

        notFound.Should().BeAssignableTo<MetaSourceException>();
        notFound.Should().BeAssignableTo<Exception>();
        notFound.Uid.Should().Be("test.uid");
        notFound.Version.Should().Be("1.0");

        unavailable.Should().BeAssignableTo<MetaSourceException>();
        malformed.Should().BeAssignableTo<MetaSourceException>();
    }

    [Theory]
    [InlineData("../escape:artifact:1.0")]
    [InlineData("group:../artifact:1.0")]
    [InlineData("group:artifact:../1.0")]
    [InlineData("group:artifact:1.0:../classifier")]
    [InlineData("group:artifact:1.0@../zip")]
    public void MavenCoordinate_RejectsTraversalSegments(string coordinate)
    {
        var act = () => MavenCoordinate.ToRelativePath(coordinate);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void MavenCoordinate_AcceptsRealCoordinates()
    {
        MavenCoordinate.ToRelativePath("net.minecraft:launchwrapper:1.12")
            .Should().Be("net/minecraft/launchwrapper/1.12/launchwrapper-1.12.jar");
        MavenCoordinate.ToRelativePath("org.lwjgl:lwjgl:3.3.3:natives-linux")
            .Should().Be("org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-linux.jar");
        MavenCoordinate.ToRelativePath("de.oceanlabs.mcp:mcp_config:1.20.1@zip")
            .Should().Be("de/oceanlabs/mcp/mcp_config/1.20.1/mcp_config-1.20.1.zip");
    }

    [Fact]
    public void IMetaSource_Interface_Implemented()
    {
        var interfaceType = typeof(IMetaSource);
        interfaceType.IsInterface.Should().BeTrue();

        var methods = interfaceType.GetMethods();
        methods.Should().Contain(m =>
            m.Name == "GetIndexAsync" &&
            m.ReturnType == typeof(Task<IReadOnlyList<MetaComponentRef>>));

        methods.Should().Contain(m =>
            m.Name == "GetComponentAsync" &&
            m.ReturnType == typeof(Task<MetaComponent?>));
    }
}
