using FluentAssertions;
using NSubstitute;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Java;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Tests;

public class JavaRuntimeServiceDescriptionTests
{
    [Fact]
    public async Task DescribeAsync_SourceUnavailable_ThrowsRuntimeNotFound()
    {
        var source = Substitute.For<IJavaRuntimeSource>();
        source.DescribeAsync(Arg.Any<JavaRequirement>(), Arg.Any<CancellationToken>())
            .Returns((JavaRuntimePlan?)null);
        var service = new JavaRuntimeService(
            Substitute.For<IJavaRuntimeLocator>(), source: source);

        var act = () => service.DescribeAsync(new JavaRequirement { MajorVersions = [17] });

        await act.Should().ThrowAsync<JavaRuntimeNotFoundException>();
    }

    [Fact]
    public async Task DescribeAsync_Cancellation_Propagates()
    {
        var source = Substitute.For<IJavaRuntimeSource>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        source.DescribeAsync(Arg.Any<JavaRequirement>(), cts.Token)
            .Returns(Task.FromCanceled<JavaRuntimePlan?>(cts.Token));
        var service = new JavaRuntimeService(
            Substitute.For<IJavaRuntimeLocator>(), source: source);

        var act = () => service.DescribeAsync(new JavaRequirement(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
