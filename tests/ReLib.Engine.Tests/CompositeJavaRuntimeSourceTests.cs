using FluentAssertions;
using NSubstitute;
using ReLib.Engine.Installer;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Java.Sources;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Java.Tests;

public class CompositeJavaRuntimeSourceTests
{
    private static readonly PathsConfig TestPaths = new();
    private static readonly JavaRequirement AnyRequirement = new();

    [Fact]
    public async Task TryInstallAsync_FirstSourceSucceeds_ReturnsFirst()
    {
        var source1 = Substitute.For<IJavaRuntimeSource>();
        source1.TryInstallAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default)
            .Returns("/path/to/java1");
        var source2 = Substitute.For<IJavaRuntimeSource>();
        source2.TryInstallAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default)
            .Returns("/path/to/java2");

        var composite = new CompositeJavaRuntimeSource(source1, source2);
        var result = await composite.TryInstallAsync(AnyRequirement, TestPaths);

        result.Should().Be("/path/to/java1");
        await source2.DidNotReceive().TryInstallAsync(
            Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default);
    }

    [Fact]
    public async Task TryInstallAsync_FirstFailsSecondSucceeds_ReturnsSecond()
    {
        var source1 = Substitute.For<IJavaRuntimeSource>();
        source1.TryInstallAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default)
            .Returns((string?)null);
        var source2 = Substitute.For<IJavaRuntimeSource>();
        source2.TryInstallAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default)
            .Returns("/path/to/java2");

        var composite = new CompositeJavaRuntimeSource(source1, source2);
        var result = await composite.TryInstallAsync(AnyRequirement, TestPaths);

        result.Should().Be("/path/to/java2");
    }

    [Fact]
    public async Task TryInstallAsync_AllFail_ReturnsNull()
    {
        var source1 = Substitute.For<IJavaRuntimeSource>();
        source1.TryInstallAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default)
            .Returns((string?)null);
        var source2 = Substitute.For<IJavaRuntimeSource>();
        source2.TryInstallAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default)
            .Returns((string?)null);

        var composite = new CompositeJavaRuntimeSource(source1, source2);
        var result = await composite.TryInstallAsync(AnyRequirement, TestPaths);

        result.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_EmptySources_ReturnsNull()
    {
        var composite = new CompositeJavaRuntimeSource();
        var result = await composite.TryInstallAsync(AnyRequirement, TestPaths);

        result.Should().BeNull();
    }

    [Fact]
    public async Task TryInstallAsync_SourceThrows_ContinuesToNext()
    {
        var source1 = Substitute.For<IJavaRuntimeSource>();
        source1.TryInstallAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default)
            .Returns(Task.FromException<string?>(new HttpRequestException("Network error")));
        var source2 = Substitute.For<IJavaRuntimeSource>();
        source2.TryInstallAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(), null, null, default)
            .Returns("/path/to/java2");

        var composite = new CompositeJavaRuntimeSource(source1, source2);
        var result = await composite.TryInstallAsync(AnyRequirement, TestPaths);

        result.Should().Be("/path/to/java2");
    }

    [Fact]
    public void Constructor_NullSources_Throws()
    {
        var act = () => new CompositeJavaRuntimeSource(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Constructor_ParamsNull_Throws()
    {
        var act = () => new CompositeJavaRuntimeSource((IJavaRuntimeSource[])null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public async Task TryInstallAsync_PassesRequirementToSources()
    {
        var requirement = new JavaRequirement { MajorVersions = [17], ComponentName = "jre-legacy" };
        var source1 = Substitute.For<IJavaRuntimeSource>();
        source1.TryInstallAsync(requirement, TestPaths, null, null, default)
            .Returns("/path/to/java");

        var composite = new CompositeJavaRuntimeSource(source1);
        var result = await composite.TryInstallAsync(requirement, TestPaths);

        result.Should().Be("/path/to/java");
    }
}
