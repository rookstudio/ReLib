using FluentAssertions;
using NSubstitute;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Java.Sources;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Java.Tests;

public class MojangJavaRuntimeSourceTests
{
    [Fact]
    public async Task DescribeAsync_ReturnsBoundedFilesWithoutInstalling()
    {
        using var http = new HttpClient();
        var installer = Substitute.For<IGameInstaller>();
        var resolver = Substitute.For<IJavaRuntimeManifestResolver>();
        resolver.FindComponentAsync("java-runtime-gamma", Arg.Any<CancellationToken>())
            .Returns(new JavaRuntimeInfo
            {
                ComponentName = "java-runtime-gamma",
                ManifestUrl = "https://example.invalid/runtime.json",
            });
        resolver.GetFilesAsync("https://example.invalid/runtime.json", Arg.Any<CancellationToken>())
            .Returns(
            [
                new JavaFileEntry
                {
                    Name = "bin/java",
                    Url = "https://example.invalid/bin/java",
                    Sha1 = new string('a', 40),
                    Size = 42,
                    Executable = true,
                },
            ]);
        var source = new MojangJavaRuntimeSource(http, installer, resolver);

        var plan = await source.DescribeAsync(new JavaRequirement
        {
            ComponentName = "java-runtime-gamma",
            MajorVersions = [17],
        });

        plan.Should().NotBeNull();
        plan!.Provider.Should().Be("mojang");
        plan.RuntimeId.Should().Be("java-runtime-gamma");
        plan.MajorVersion.Should().Be(17);
        plan.ExecutablePath.Should().Be("bin/java");
        plan.Recipe.Kind.Should().Be(JavaRuntimeTreeRecipeKind.Files);
        plan.Artifacts.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new JavaRuntimeArtifact
            {
                Url = "https://example.invalid/bin/java",
                DigestAlgorithm = JavaRuntimeDigestAlgorithm.Sha1,
                Digest = new string('a', 40),
                Size = 42,
                RelativePath = "bin/java",
                Executable = true,
                UnixMode = 0x1ED,
            });
        await installer.DidNotReceiveWithAnyArgs().InstallAsync(default!);
    }

    [Theory]
    [InlineData(8, "jre-legacy")]
    [InlineData(16, "java-runtime-alpha")]
    [InlineData(17, "java-runtime-gamma")]
    [InlineData(21, "java-runtime-delta")]
    [InlineData(25, "java-runtime-epsilon")]
    public async Task DescribeAsync_MajorWithoutComponent_SelectsMatchingRuntime(
        int major, string componentName)
    {
        using var http = new HttpClient();
        var installer = Substitute.For<IGameInstaller>();
        var resolver = CreateManifestResolver("jre-legacy", componentName);
        var source = new MojangJavaRuntimeSource(http, installer, resolver);

        var plan = await source.DescribeAsync(new JavaRequirement { MajorVersions = [major] });

        plan.Should().NotBeNull();
        plan!.MajorVersion.Should().Be(major);
        plan.RuntimeId.Should().Be(componentName);
        plan.Artifacts.Should().ContainSingle().Which.Url.Should()
            .Be($"https://example.invalid/{componentName}/bin/java");
        await resolver.Received(1).FindComponentAsync(componentName, Arg.Any<CancellationToken>());
        await installer.DidNotReceiveWithAnyArgs().InstallAsync(default!);
    }

    [Fact]
    public async Task DescribeAsync_CalendarReleaseRequiresJava25()
    {
        // Minecraft 26.1 declares java-runtime-epsilon and major 25. The explicit component must
        // resolve to the runtime it actually ships rather than returning null.
        using var http = new HttpClient();
        var installer = Substitute.For<IGameInstaller>();
        var resolver = CreateManifestResolver("java-runtime-epsilon");
        var source = new MojangJavaRuntimeSource(http, installer, resolver);

        var plan = await source.DescribeAsync(new JavaRequirement
        {
            ComponentName = "java-runtime-epsilon",
            MajorVersions = [25],
        });

        plan.Should().NotBeNull();
        plan!.RuntimeId.Should().Be("java-runtime-epsilon");
        plan.MajorVersion.Should().Be(25);
        await installer.DidNotReceiveWithAnyArgs().InstallAsync(default!);
    }

    [Theory]
    [InlineData("../bin/java", 42, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("bin/java", 0, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("bin/java", 42, "")]
    public async Task DescribeAsync_InvalidPublisherBounds_Refuses(
        string name, long size, string sha1)
    {
        using var http = new HttpClient();
        var resolver = Substitute.For<IJavaRuntimeManifestResolver>();
        resolver.FindComponentAsync("jre-legacy", Arg.Any<CancellationToken>())
            .Returns(new JavaRuntimeInfo
            {
                ComponentName = "jre-legacy",
                ManifestUrl = "https://example.invalid/runtime.json",
            });
        resolver.GetFilesAsync("https://example.invalid/runtime.json", Arg.Any<CancellationToken>())
            .Returns(
            [
                new JavaFileEntry
                {
                    Name = name,
                    Url = "https://example.invalid/java",
                    Sha1 = sha1,
                    Size = size,
                    Executable = true,
                },
            ]);
        var source = new MojangJavaRuntimeSource(http, Substitute.For<IGameInstaller>(), resolver);

        var act = () => source.DescribeAsync(new JavaRequirement());

        await act.Should().ThrowAsync<InvalidDataException>();
    }

    [Fact]
    public async Task DescribeAsync_CancelledManifestResolution_PropagatesCancellation()
    {
        using var http = new HttpClient();
        var resolver = Substitute.For<IJavaRuntimeManifestResolver>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        resolver.FindComponentAsync("jre-legacy", cts.Token)
            .Returns(Task.FromCanceled<JavaRuntimeInfo?>(cts.Token));
        var source = new MojangJavaRuntimeSource(
            http, Substitute.For<IGameInstaller>(), resolver);

        var act = () => source.DescribeAsync(new JavaRequirement(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task TryInstallAsync_ManifestResolutionCancelled_PropagatesCancellation()
    {
        using var http = new HttpClient();
        var installer = Substitute.For<IGameInstaller>();
        var resolver = Substitute.For<IJavaRuntimeManifestResolver>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        resolver.FindComponentAsync("jre-legacy", cts.Token)
            .Returns(Task.FromCanceled<JavaRuntimeInfo?>(cts.Token));
        var source = new MojangJavaRuntimeSource(http, installer, resolver);

        var act = () => source.TryInstallAsync(
            new JavaRequirement(), new PathsConfig(), ct: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await installer.DidNotReceiveWithAnyArgs().InstallAsync(default!);
    }

    [Fact]
    public async Task DescribeAsync_LegacyComponentWithNewerMajorRequested_ReportsTrueLegacyMajor()
    {
        // A Minecraft manifest that omits an explicit Java component defaults to jre-legacy,
        // whose runtime is Java 8. Even when the requirement also lists a newer major, the
        // reported major must be the component's true major, not the requested one.
        using var http = new HttpClient();
        var installer = Substitute.For<IGameInstaller>();
        var resolver = CreateManifestResolver("jre-legacy");
        var source = new MojangJavaRuntimeSource(http, installer, resolver);

        var plan = await source.DescribeAsync(new JavaRequirement
        {
            ComponentName = "jre-legacy",
            MajorVersions = [21, 8],
        });

        plan.Should().NotBeNull();
        plan!.RuntimeId.Should().Be("jre-legacy");
        plan.MajorVersion.Should().Be(8);
        await resolver.Received(1).FindComponentAsync("jre-legacy", Arg.Any<CancellationToken>());
        await installer.DidNotReceiveWithAnyArgs().InstallAsync(default!);
    }

    [Fact]
    public async Task DescribeAsync_IncompatibleRequiredMajor_ReturnsNullWithoutFabricating()
    {
        // jre-legacy ships Java 8; a requirement that names it but demands only Java 21
        // is unsatisfiable and must yield null rather than a mislabeled description.
        using var http = new HttpClient();
        var installer = Substitute.For<IGameInstaller>();
        var resolver = CreateManifestResolver("jre-legacy");
        var source = new MojangJavaRuntimeSource(http, installer, resolver);

        var plan = await source.DescribeAsync(new JavaRequirement
        {
            ComponentName = "jre-legacy",
            MajorVersions = [21],
        });

        plan.Should().BeNull();
        await resolver.DidNotReceiveWithAnyArgs().FindComponentAsync(default!);
    }

    [Fact]
    public async Task DescribeAsync_UnknownRequiredMajorWithoutComponent_ReturnsNull()
    {
        using var http = new HttpClient();
        var installer = Substitute.For<IGameInstaller>();
        var resolver = CreateManifestResolver("jre-legacy");
        var source = new MojangJavaRuntimeSource(http, installer, resolver);

        var plan = await source.DescribeAsync(new JavaRequirement { MajorVersions = [11] });

        plan.Should().BeNull();
        await resolver.DidNotReceiveWithAnyArgs().FindComponentAsync(default!);
    }

    [Fact]
    public async Task DescribeAsync_ModernVersion_ResolvesComponentAndTrueMajor()
    {
        using var http = new HttpClient();
        var installer = Substitute.For<IGameInstaller>();
        var resolver = CreateManifestResolver("java-runtime-delta");
        var source = new MojangJavaRuntimeSource(http, installer, resolver);

        var plan = await source.DescribeAsync(new JavaRequirement
        {
            ComponentName = "java-runtime-delta",
            MajorVersions = [21],
        });

        plan.Should().NotBeNull();
        plan!.RuntimeId.Should().Be("java-runtime-delta");
        plan.MajorVersion.Should().Be(21);
        await resolver.Received(1)
            .FindComponentAsync("java-runtime-delta", Arg.Any<CancellationToken>());
    }

    private static IJavaRuntimeManifestResolver CreateManifestResolver(params string[] componentNames)
    {
        var resolver = Substitute.For<IJavaRuntimeManifestResolver>();
        foreach (var componentName in componentNames.Distinct())
        {
            var manifestUrl = $"https://example.invalid/{componentName}/runtime.json";
            resolver.FindComponentAsync(componentName, Arg.Any<CancellationToken>())
                .Returns(new JavaRuntimeInfo
                {
                    ComponentName = componentName,
                    ManifestUrl = manifestUrl,
                });
            resolver.GetFilesAsync(manifestUrl, Arg.Any<CancellationToken>())
                .Returns(
                [
                    new JavaFileEntry
                    {
                        Name = "bin/java",
                        Url = $"https://example.invalid/{componentName}/bin/java",
                        Sha1 = new string('a', 40),
                        Size = 42,
                        Executable = true,
                    },
                ]);
        }

        return resolver;
    }
}
