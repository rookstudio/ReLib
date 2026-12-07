using FluentAssertions;
using NSubstitute;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Launch;
using ReLib.Engine.Launch.Tiers;
using ReLib.Engine.Placeholders;
using ReLib.Engine.Process;
using ReLib.Engine.Traits;
using ReLib.Meta.Abstractions.Components;
using ReLib.Meta.Abstractions.Libraries;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Tests;

/// <summary>Tests the Launch module through its single interface: the Java step chain,
/// the late-bound classpath pass, tier dispatch, pre/post hooks, and the print == launch
/// invariant. Everything except the module itself is a substitute or a pure value.</summary>
public class LaunchExecutorTests
{
    private static LaunchProfile CreateProfile(
        LaunchTier tier = LaunchTier.Vanilla,
        IReadOnlyList<string>? jvmArgs = null,
        IReadOnlyList<string>? gameArgs = null,
        IReadOnlyList<ReLib.Meta.Abstractions.Libraries.LibraryEntry>? libraries = null)
    {
        return new LaunchProfile
        {
            Tier = tier,
            MainClass = "net.minecraft.client.main.Main",
            JvmArguments = jvmArgs ?? ["-Xmx2G"],
            GameArguments = gameArgs ?? [],
            Libraries = libraries ?? [],
            ModuleLibraries = [],
            Traits = new HashSet<string>(),
        };
    }

    private static PlaceholderContext CreateContext(
        string? javaPath = null,
        string? clientJarPath = null,
        GamePathsPlaceholders? gamePaths = null)
    {
        return new PlaceholderContext
        {
            Player = new PlayerPlaceholders { Name = "Player1" },
            Version = new VersionPlaceholders { Name = "1.20.4" },
            GamePaths = gamePaths ?? new GamePathsPlaceholders
            {
                GameDirectory = "/games",
                AssetsRoot = "/games/assets",
                AssetsIndexName = "12",
                NativesDirectory = "/games/natives",
                LibraryDirectory = "/games/libraries",
                ClientJarPath = clientJarPath,
            },
            Runtime = new RuntimePlaceholders { JavaPath = javaPath },
        };
    }

    /// <summary>Captures the exact config handed to the process launcher.</summary>
    private sealed class RecordingLauncher : IProcessLauncher
    {
        public ProcessLaunchConfig? LastConfig { get; private set; }

        public Task<ProcessResult> RunAsync(
            ProcessLaunchConfig config, bool waitForExit = true, CancellationToken ct = default)
        {
            LastConfig = config;
            return Task.FromResult(new ProcessResult { ExitCode = 0 });
        }

        public string BuildCommandLine(ProcessLaunchConfig config) =>
            $"{config.JavaPath} {string.Join(' ', config.JvmArguments)} {config.MainClass} {string.Join(' ', config.GameArguments)}";
    }

    private static LaunchExecutor CreateExecutor(
        IJavaRuntimeService? javaService = null,
        RecordingLauncher? launcher = null,
        IShellCommandRunner? shellRunner = null,
        ILaunchTierStrategies? withTierStrategies = null)
    {
        var java = javaService ?? CreateJavaService("/usr/bin/java");
        return new LaunchExecutor(
            java,
            launcher ?? new RecordingLauncher(),
            shellRunner ?? Substitute.For<IShellCommandRunner>(),
            new PlaceholderResolver(),
            new TraitApplier(),
            withTierStrategies ?? LaunchTierStrategies.CreateDefault());
    }

    private static IJavaRuntimeService CreateJavaService(string javaPath)
    {
        var java = Substitute.For<IJavaRuntimeService>();
        java.InspectAsync(
                Arg.Any<string>(), Arg.Any<JavaRequirement>(), Arg.Any<CancellationToken>())
            .Returns(call => new JavaRuntimeResolution { JavaPath = call.ArgAt<string>(0) });
        java.LocateAsync(Arg.Any<JavaRequirement>(), Arg.Any<CancellationToken>())
            .Returns(new JavaRuntimeResolution { JavaPath = javaPath });
        java.ResolveAsync(Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(),
                Arg.Any<IProgress<FileProgress>>(), Arg.Any<IProgress<ByteProgress>>(),
                Arg.Any<CancellationToken>())
            .Returns(new JavaRuntimeResolution { JavaPath = javaPath });
        return java;
    }

    // ── Java step ───────────────────────────────────────────────

    [Fact]
    public async Task ExplicitJavaPath_IsInspectedWithoutDiscoveryOrInstallation()
    {
        var java = Substitute.For<IJavaRuntimeService>();
        java.InspectAsync(
                "/custom/java/bin/java",
                Arg.Any<JavaRequirement>(),
                Arg.Any<CancellationToken>())
            .Returns(new JavaRuntimeResolution { JavaPath = "/custom/java/bin/java" });
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(java, launcher);

        var profile = CreateProfile();
        var context = CreateContext(javaPath: "/custom/java/bin/java");

        await executor.LaunchAsync(profile, context, new PathsConfig());

        launcher.LastConfig!.JavaPath.Should().Be("/custom/java/bin/java");
        await java.Received(1).InspectAsync(
            "/custom/java/bin/java",
            Arg.Any<JavaRequirement>(),
            Arg.Any<CancellationToken>());
        await java.DidNotReceive().LocateAsync(Arg.Any<JavaRequirement>(), Arg.Any<CancellationToken>());
        await java.DidNotReceive().ResolveAsync(
            Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(),
            Arg.Any<IProgress<FileProgress>>(), Arg.Any<IProgress<ByteProgress>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProfileWithoutRequirement_ResolvesThroughLocate()
    {
        var java = CreateJavaService("/usr/bin/java");
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(java, launcher);

        await executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig());

        launcher.LastConfig!.JavaPath.Should().Be("/usr/bin/java");
        await java.Received(1).LocateAsync(Arg.Any<JavaRequirement>(), Arg.Any<CancellationToken>());
        await java.DidNotReceive().ResolveAsync(
            Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(),
            Arg.Any<IProgress<FileProgress>>(), Arg.Any<IProgress<ByteProgress>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProfileWithRequirement_ResolvesThroughEnsure()
    {
        var java = CreateJavaService("/opt/runtime/bin/java");
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(java, launcher);

        var profile = CreateProfile() with
        {
            JavaRequirement = new JavaRequirement { MajorVersions = [17] },
        };

        await executor.LaunchAsync(profile, CreateContext(), new PathsConfig());

        launcher.LastConfig!.JavaPath.Should().Be("/opt/runtime/bin/java");
        await java.Received(1).ResolveAsync(
            Arg.Any<JavaRequirement>(), Arg.Any<PathsConfig>(),
            Arg.Any<IProgress<FileProgress>>(), Arg.Any<IProgress<ByteProgress>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoJava_ThrowsJavaRuntimeNotFoundException()
    {
        var java = Substitute.For<IJavaRuntimeService>();
        java.LocateAsync(Arg.Any<JavaRequirement>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<JavaRuntimeResolution>(new JavaRuntimeNotFoundException("no java")));
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(java, launcher);

        var act = () => executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig());

        await act.Should().ThrowAsync<JavaRuntimeNotFoundException>();
        launcher.LastConfig.Should().BeNull();
    }

    // ── Late-bound classpath ────────────────────────────────────

    [Fact]
    public async Task ClasspathPlaceholder_EmbeddedInJvmArg_IsSubstituted()
    {
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher);

        // ${classpath} embedded in a compound argument survives the resolver (late-bound)
        // and must be substituted by the module's single pass.
        var profile = CreateProfile(
            jvmArgs: ["-Dfoo=${classpath}", "-Xmx2G"],
            libraries:
            [
                new ReLib.Meta.Abstractions.Libraries.LibraryEntry { Name = "org.test:lib:1.0" },
            ]);
        var context = CreateContext(clientJarPath: "/games/1.20.4.jar");

        await executor.LaunchAsync(profile, context, new PathsConfig());

        launcher.LastConfig!.JvmArguments.Should().Contain(arg => arg == "-Dfoo=" + GetClasspath(context));
    }

    [Fact]
    public async Task ModulePathToken_WithoutModuleLibraries_IsDropped()
    {
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher);

        var profile = CreateProfile(
            tier: LaunchTier.ModLauncher,
            jvmArgs: ["${module_path}", "-Xmx2G"]);

        await executor.LaunchAsync(profile, CreateContext(), new PathsConfig());

        launcher.LastConfig!.JvmArguments.Should().NotContain("${module_path}");
        launcher.LastConfig!.JvmArguments.Should().NotContain("-p");
    }

    [Fact]
    public async Task ModLauncher_WithModuleLibraries_EmitsModulePath()
    {
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher);

        var profile = new LaunchProfile
        {
            Tier = LaunchTier.ModLauncher,
            MainClass = "cpw.mods.bootstraplauncher.BootstrapLauncher",
            JvmArguments = ["-Dforgewrapper.librariesDir=${classpath}"],
            GameArguments = [],
            Libraries =
            [
                new ReLib.Meta.Abstractions.Libraries.LibraryEntry
                {
                    Name = "org.test:module-lib:1.0",
                },
            ],
            ModuleLibraries =
            [
                new ReLib.Meta.Abstractions.Libraries.LibraryEntry
                {
                    Name = "org.test:module-lib:1.0",
                },
            ],
            Traits = new HashSet<string>(),
        };

        await executor.LaunchAsync(profile, CreateContext(), new PathsConfig());

        launcher.LastConfig!.JvmArguments.Should().Contain("-p");
        launcher.LastConfig!.JvmArguments.Should().NotContain("${classpath}");
    }

    // ── Print == launch ─────────────────────────────────────────

    [Fact]
    public async Task BuildCommandLine_MatchesLaunchPipeline()
    {
        var java = CreateJavaService("/usr/bin/java");
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(java, launcher);

        var profile = CreateProfile(jvmArgs: ["-Xmx2G", "${classpath}"]);
        var context = CreateContext();

        var printed = await executor.BuildCommandLineAsync(profile, context);
        var launched = await executor.LaunchAsync(profile, context, new PathsConfig());

        launched.ExitCode.Should().Be(0);
        printed.Should().Be(launcher.BuildCommandLine(launcher.LastConfig!));
    }

    [Fact]
    public async Task DescribeLaunch_ReturnsTheConfigThatExactStartUsesVerbatim()
    {
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher);
        var profile = CreateProfile(jvmArgs: ["-Xmx2G", "${classpath}"]);
        var context = CreateContext();

        var described = await executor.DescribeLaunchAsync(profile, context, new PathsConfig());
        launcher.LastConfig.Should().BeNull();

        var result = await executor.LaunchAsync(described);

        result.ExitCode.Should().Be(0);
        launcher.LastConfig.Should().BeSameAs(described);
        described.MainClass.Should().Be(profile.MainClass);
        described.JvmArguments.Should().NotContain("${classpath}");
    }

    // ── Pre/post hooks ──────────────────────────────────────────

    [Fact]
    public async Task PreLaunchFailure_AbortsLaunch()
    {
        var shellRunner = Substitute.For<IShellCommandRunner>();
        shellRunner.RunAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult { ExitCode = 1 });
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher, shellRunner: shellRunner);

        var act = () => executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig(),
            new LaunchOptions { PreLaunchCommand = "check" });

        await act.Should().ThrowAsync<InvalidOperationException>();
        launcher.LastConfig.Should().BeNull();
    }

    [Fact]
    public async Task PreLaunchHook_ComesFromPerCallOptions()
    {
        var shellRunner = Substitute.For<IShellCommandRunner>();
        shellRunner.RunAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult { ExitCode = 0 });
        var executor = CreateExecutor(shellRunner: shellRunner);

        await executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig(),
            new LaunchOptions { PreLaunchCommand = "pre-hook" });

        await shellRunner.Received(1).RunAsync("pre-hook", "/games", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Environment_FromPerCallOptions_ReachesProcessConfig()
    {
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher);
        var env = new Dictionary<string, string> { ["MESA_GL_VERSION_OVERRIDE"] = "4.6", ["DRI_PRIME"] = "1" };

        await executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig(),
            new LaunchOptions { Environment = env });

        launcher.LastConfig!.EnvironmentVariables.Should().BeEquivalentTo(env);
    }

    [Fact]
    public async Task NoOptions_LeavesEnvironmentNull()
    {
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher);

        await executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig());

        launcher.LastConfig!.EnvironmentVariables.Should().BeNull();
    }

    [Fact]
    public async Task NoOptions_SkipsPreLaunchHook()
    {
        var shellRunner = Substitute.For<IShellCommandRunner>();
        var executor = CreateExecutor(shellRunner: shellRunner);

        await executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig());

        await shellRunner.DidNotReceive().RunAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PostExitHook_RunsWhenWaitingForExit()
    {
        var shellRunner = Substitute.For<IShellCommandRunner>();
        shellRunner.RunAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult { ExitCode = 0 });
        var executor = CreateExecutor(shellRunner: shellRunner);

        await executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig(),
            new LaunchOptions { PostExitCommand = "cleanup" }, waitForExit: true);

        await shellRunner.Received(1).RunAsync("cleanup", "/games", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PostExitHook_SkippedForDetachedLaunch()
    {
        var shellRunner = Substitute.For<IShellCommandRunner>();
        shellRunner.RunAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult { ExitCode = 0 });
        var executor = CreateExecutor(shellRunner: shellRunner);

        await executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig(),
            new LaunchOptions { PostExitCommand = "cleanup" }, waitForExit: false);

        await shellRunner.DidNotReceive().RunAsync("cleanup", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ── Tier dispatch ───────────────────────────────────────────

    [Fact]
    public async Task CustomTierStrategies_AreHonoured()
    {
        var custom = Substitute.For<ILaunchTierStrategies>();
        custom.Resolve(LaunchTier.Vanilla)
            .Returns(new VanillaTierStrategy());

        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher, withTierStrategies: custom);

        await executor.LaunchAsync(CreateProfile(), CreateContext(), new PathsConfig());

        custom.Received(1).Resolve(LaunchTier.Vanilla);
    }

    private static string GetClasspath(PlaceholderContext context)
    {
        var libDir = context.GamePaths.LibraryDirectory
            ?? Path.Combine(context.GamePaths.GameDirectory, "libraries");
        var entries = new List<string>
        {
            Path.Combine(libDir, "org", "test", "lib", "1.0", "lib-1.0.jar"),
        };
        if (context.GamePaths.ClientJarPath != null)
            entries.Add(context.GamePaths.ClientJarPath);
        return string.Join(Path.PathSeparator, entries);
    }

    // ── loader readiness ────────────────────────────────────────

    [Fact]
    public async Task ProfileRequiringInstallerProcessors_IsRefusedByDefault()
    {
        var java = Substitute.For<IJavaRuntimeService>();
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(java, launcher);
        var profile = CreateProfile() with { RequiresInstallerProcessing = true };

        var act = () => executor.DescribeLaunchAsync(
            profile, CreateContext(javaPath: "/usr/bin/java"), new PathsConfig());

        await act.Should().ThrowAsync<LoaderInstallationRequiredException>()
            .WithMessage("*AllowPreinstalledLoader*");
        launcher.LastConfig.Should().BeNull();
        await java.DidNotReceive().InspectAsync(
            Arg.Any<string>(), Arg.Any<JavaRequirement>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProfileRequiringInstallerProcessors_DescribesWhenTheCallerOptsIn()
    {
        var launcher = new RecordingLauncher();
        var executor = CreateExecutor(launcher: launcher);
        var profile = CreateProfile() with { RequiresInstallerProcessing = true };

        var config = await executor.DescribeLaunchAsync(
            profile,
            CreateContext(javaPath: "/usr/bin/java"),
            new PathsConfig(),
            new LaunchOptions { AllowPreinstalledLoader = true });

        config.JavaPath.Should().Be("/usr/bin/java");
        launcher.LastConfig.Should().BeNull();
    }

    [Fact]
    public async Task UnreadyProfile_IsRefusedBeforeAPreLaunchHookRuns()
    {
        var shell = Substitute.For<IShellCommandRunner>();
        var executor = CreateExecutor(shellRunner: shell);
        var profile = CreateProfile() with { RequiresInstallerProcessing = true };
        var options = new LaunchOptions { PreLaunchCommand = "touch should-not-run" };

        var act = () => executor.LaunchAsync(
            profile, CreateContext(javaPath: "/usr/bin/java"), new PathsConfig(), options);

        await act.Should().ThrowAsync<LoaderInstallationRequiredException>();
        await shell.DidNotReceive().RunAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LaunchOptions_StreamingSinkAndCaptureFlagReachTheConfig()
    {
        var sink = new CapturingProgress<ProcessOutputLine>();
        var executor = CreateExecutor();

        var config = await executor.DescribeLaunchAsync(
            CreateProfile(),
            CreateContext(javaPath: "/usr/bin/java"),
            new PathsConfig(),
            new LaunchOptions { OutputProgress = sink, CaptureOutput = false });

        config.OutputProgress.Should().BeSameAs(sink);
        config.CaptureOutput.Should().BeFalse();
    }

    private sealed class CapturingProgress<T> : IProgress<T>
    {
        public void Report(T value) { }
    }

    [Fact]
    public async Task CustomContextWithoutAFilter_StillCensorsTheSessionToken()
    {
        var executor = CreateExecutor();
        var context = CreateContext(javaPath: "/usr/bin/java") with
        {
            Player = new PlayerPlaceholders
            {
                Name = "Player1",
                AccessToken = "SECRET-TOKEN",
                Uuid = "11111111-2222-3333-4444-555555555555",
            },
        };
        var profile = CreateProfile(
            gameArgs: ["--accessToken", "${auth_access_token}", "--uuid", "${auth_uuid}"]);

        var config = await executor.DescribeLaunchAsync(profile, context, new PathsConfig());

        config.CensorFilter.Should().NotBeNull();
        config.CensorFilter!.Should().ContainKey("SECRET-TOKEN");
        var preview = new ProcessLauncher().BuildCommandLine(config);
        preview.Should().NotContain("SECRET-TOKEN");
        preview.Should().Contain("<access_token>");
    }

    [Fact]
    public async Task OfflineSentinelToken_IsNotAutoCensored()
    {
        var executor = CreateExecutor();
        var context = CreateContext(javaPath: "/usr/bin/java") with
        {
            Player = new PlayerPlaceholders
            {
                Name = "Player1",
                AccessToken = "0",
                Uuid = "11111111-2222-3333-4444-555555555555",
            },
        };
        var profile = CreateProfile(
            gameArgs: ["--version", "1.20.4", "--accessToken", "${auth_access_token}"]);

        var config = await executor.DescribeLaunchAsync(profile, context, new PathsConfig());

        config.CensorFilter.Should().NotBeNull();
        config.CensorFilter!.Should().NotContainKey("0");
        var preview = new ProcessLauncher().BuildCommandLine(config);
        preview.Should().Contain("1.20.4");
        preview.Should().Contain("--accessToken 0");
    }

    [Fact]
    public async Task InstallerProcessedProfile_LaunchesWithoutThePreinstalledOptIn()
    {
        var root = Path.Combine(Path.GetTempPath(), "relib-ready-" + Guid.NewGuid().ToString("N"));
        var gameDir = Path.Combine(root, "instance");
        var libraryDir = Path.Combine(root, "libraries");
        var patched = Path.Combine(
            libraryDir,
            "net/minecraftforge/forge/1.20.1-47.4.10/forge-1.20.1-47.4.10-client.jar");

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(patched)!);
            await File.WriteAllTextAsync(patched, "patched");

            var installer = new InstallerProfile
            {
                Id = "net.minecraftforge:1.20.1-47.4.10",
                MinecraftVersion = "1.20.1",
                InstallerJar = LibraryEntry.FromDirectUrl(
                    "net.minecraftforge:forge:1.20.1-47.4.10:installer",
                    "https://example.invalid/installer.jar"),
                Data = new Dictionary<string, InstallerDataValue>(StringComparer.Ordinal)
                {
                    ["PATCHED"] = new()
                    {
                        Client = "[net.minecraftforge:forge:1.20.1-47.4.10:client]",
                    },
                },
            };
            var profile = CreateProfile() with
            {
                RequiresInstallerProcessing = true,
                Installer = installer,
            };
            var context = CreateContext(javaPath: "/usr/bin/java", gamePaths: new GamePathsPlaceholders
            {
                GameDirectory = gameDir,
                AssetsRoot = Path.Combine(gameDir, "assets"),
                AssetsIndexName = "1.20",
                NativesDirectory = Path.Combine(gameDir, "natives"),
                LibraryDirectory = libraryDir,
            });

            var config = await CreateExecutor().DescribeLaunchAsync(
                profile, context, new PathsConfig());

            config.JavaPath.Should().Be("/usr/bin/java");
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
            catch (IOException) { /* best effort */ }
        }
    }
}
