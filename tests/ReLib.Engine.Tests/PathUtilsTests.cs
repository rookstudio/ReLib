using FluentAssertions;
using ReLib.Engine.Launch;
using ReLib.Engine.Abstractions.Launch;
using Xunit;

namespace ReLib.Engine.Tests;

public class PathUtilsTests
{
    [Fact]
    public void MavenToRelativePath_StandardCoordinate_UsesJarExtension()
    {
        PathUtils.MavenToRelativePath("org.ow2.asm:asm:9.7")
            .Should().Be("org/ow2/asm/asm/9.7/asm-9.7.jar");
    }

    [Fact]
    public void MavenToRelativePath_WithClassifier_AppendsClassifier()
    {
        PathUtils.MavenToRelativePath("net.minecraftforge:mergetool:1.1.5:api")
            .Should().Be("net/minecraftforge/mergetool/1.1.5/mergetool-1.1.5-api.jar");
    }

    [Fact]
    public void MavenToRelativePath_ExtensionSyntax_UsesDeclaredExtension()
    {
        // Maven "@ext" syntax: mcp_config is published as a .zip, not a .jar. Deriving ".jar" here
        // is what made ForgeWrapper's installer fail to find the mcp_config archive at launch.
        PathUtils.MavenToRelativePath("de.oceanlabs.mcp:mcp_config:1.20.1-20230612.114412@zip")
            .Should().Be(
                "de/oceanlabs/mcp/mcp_config/1.20.1-20230612.114412/mcp_config-1.20.1-20230612.114412.zip");
    }
}
