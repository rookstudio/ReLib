using FluentAssertions;
using NSubstitute;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Launch;
using ReLib.Engine.Launch.Tiers;
using ReLib.Engine.Placeholders;
using ReLib.Engine.Process;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Traits;
using ReLib.Meta.Abstractions.Profiles;



namespace ReLib.Engine.Tests;

public class ProcessLauncherTests
{
    [Fact]
    public void BuildCommandLine_SimpleConfig_ReturnsCorrectString()
    {
        var launcher = new ProcessLauncher();
        var config = new ProcessLaunchConfig
        {
            JavaPath = "/usr/bin/java",
            MainClass = "net.minecraft.client.main.Main",
            JvmArguments = ["-Xmx2G", "-Xms1G"],
            GameArguments = ["--username", "Player1"],
            WorkingDirectory = "/games",
        };

        var cmd = launcher.BuildCommandLine(config);

        cmd.Should().Contain("/usr/bin/java");
        cmd.Should().Contain("-Xmx2G");
        cmd.Should().Contain("net.minecraft.client.main.Main");
        cmd.Should().Contain("--username");
        cmd.Should().Contain("Player1");
    }

    [Fact]
    public void BuildCommandLine_WithAgents_IncludesJavaAgent()
    {
        var launcher = new ProcessLauncher();
        var config = new ProcessLaunchConfig
        {
            JavaPath = "java",
            MainClass = "test.Main",
            JvmArguments = ["-javaagent:agent.jar"],
            GameArguments = [],
            WorkingDirectory = ".",
        };

        var cmd = launcher.BuildCommandLine(config);

        cmd.Should().Contain("-javaagent:agent.jar");
    }

    [Fact]
    public async Task RunAsync_TrivialProcess_ReturnsResult()
    {
        var launcher = new ProcessLauncher();
        var config = new ProcessLaunchConfig
        {
            JavaPath = "dotnet",
            MainClass = "--version",
            JvmArguments = [],
            GameArguments = [],
            WorkingDirectory = Directory.GetCurrentDirectory(),
        };

        var result = await launcher.RunAsync(config);

        result.ExitCode.Should().Be(0);
        result.Stdout.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task LaunchExecutor_WithMocks_Completes()
    {
        var javaService = Substitute.For<IJavaRuntimeService>();
        javaService.LocateAsync(Arg.Any<JavaRequirement>(), Arg.Any<CancellationToken>())
            .Returns(new JavaRuntimeResolution { JavaPath = "/usr/bin/java" });

        var processLauncher = Substitute.For<IProcessLauncher>();
        processLauncher.RunAsync(Arg.Any<ProcessLaunchConfig>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult { ExitCode = 0 });

        var resolver = new PlaceholderResolver();

        var executor = new LaunchExecutor(
            javaService, processLauncher, Substitute.For<IShellCommandRunner>(),
            resolver, new TraitApplier(), LaunchTierStrategies.CreateDefault(),
            new PathsConfig());
        var profile = new LaunchProfile
        {
            MainClass = "net.minecraft.client.main.Main",
            GameArguments = ["--username ${auth_player_name}"],
            JvmArguments = ["-Xmx2G"],
            Libraries = [],
            Traits = new HashSet<string>(),
        };
        var context = new PlaceholderContext
        {
            Player = new PlayerPlaceholders
            {
                Name = "Player1",
            },
            Version = new VersionPlaceholders
            {
                Name = "1.20.4",
            },
            GamePaths = new GamePathsPlaceholders
            {
                GameDirectory = "/games",
                AssetsRoot = "/games/assets",
                AssetsIndexName = "12",
                NativesDirectory = "/games/natives",
                Classpath = "/games/libraries",
            },
        };

        var result = await executor.LaunchAsync(profile, context);

        result.ExitCode.Should().Be(0);
    }
}
