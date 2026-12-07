using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.Logging;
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
        processLauncher.RunAsync(Arg.Any<ProcessLaunchConfig>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new ProcessResult { ExitCode = 0 });

        var resolver = new PlaceholderResolver();

        var executor = new LaunchExecutor(
            javaService, processLauncher, Substitute.For<IShellCommandRunner>(),
            resolver, new TraitApplier(), LaunchTierStrategies.CreateDefault());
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

        var result = await executor.LaunchAsync(profile, context, new PathsConfig());

        result.ExitCode.Should().Be(0);
    }

    // ───────────────────── argument escaping (exact expectations) ─────────────────────
    //
    // The rest of this file asserts with Contain(), which cannot see an escaping regression:
    // "--username" is present whether the argv slot next to it reads Player1, "Player 1" or
    // "Player 1. BuildCommandLine is also what users paste into a shell to reproduce a launch and
    // what the golden command-line tests mirror, so the MSDN quoting convention needs expectations
    // that are exact to the character.

    private const char Bs = '\\';

    /// <summary>Escape a single game argument and return just that argument's rendered form.</summary>
    private static string EscapeOne(string arg)
    {
        var cmd = new ProcessLauncher().BuildCommandLine(new ProcessLaunchConfig
        {
            JavaPath = "java",
            MainClass = "M",
            JvmArguments = [],
            GameArguments = [arg],
            WorkingDirectory = "/tmp",
        });

        cmd.Should().StartWith("java M ");
        return cmd["java M ".Length..];
    }

    [Fact]
    public void EscapeArg_PlainArgument_IsLeftUnquoted()
    {
        EscapeOne("--fullscreen").Should().Be("--fullscreen");
        EscapeOne("/usr/lib/jvm/lib.jar").Should().Be("/usr/lib/jvm/lib.jar");
    }

    [Fact]
    public void EscapeArg_EmptyArgument_BecomesAnEmptyQuotedPair()
    {
        // Dropping an empty argument would shift every following argv slot by one.
        EscapeOne("").Should().Be("\"\"");
    }

    [Fact]
    public void EscapeArg_ArgumentWithWhitespace_IsQuoted()
    {
        EscapeOne("Player One").Should().Be("\"Player One\"");
        EscapeOne("a\tb").Should().Be("\"a\tb\"");
    }

    [Fact]
    public void EscapeArg_EmbeddedQuote_IsBackslashEscaped()
    {
        // a"b  →  "a\"b"
        EscapeOne("a\"b").Should().Be("\"a" + Bs + "\"b\"");
    }

    [Fact]
    public void EscapeArg_BackslashesNotPrecedingAQuote_ArePreservedLiterally()
    {
        // C:\Program Files\  is one backslash before 'P', which must not be doubled.
        EscapeOne(@"C:\Program Files\bin").Should().Be("\"C:" + Bs + "Program Files" + Bs + "bin\"");
    }

    [Fact]
    public void EscapeArg_TrailingBackslashes_AreDoubled()
    {
        // A lone trailing backslash would escape the closing quote and swallow the next argument.
        // a b\  →  "a b\\"
        EscapeOne("a b" + Bs).Should().Be("\"a b" + new string(Bs, 2) + "\"");

        // a b\\  →  "a b\\\\"
        EscapeOne("a b" + new string(Bs, 2)).Should().Be("\"a b" + new string(Bs, 4) + "\"");
    }

    [Fact]
    public void EscapeArg_BackslashesBeforeAQuote_AreDoubledThenTheQuoteIsEscaped()
    {
        // x \\"  →  "x \\\\\""   (2 backslashes doubled to 4, plus 1 escaping the quote)
        EscapeOne("x " + new string(Bs, 2) + "\"")
            .Should().Be("\"x " + new string(Bs, 5) + "\"\"");
    }

    [Fact]
    public void EscapeArg_QuotedArgumentSurvivesARoundTrip()
    {
        // What we emit must parse back to the argument we started from.
        var original = @"C:\Games\My Instance\mods";
        var escaped = EscapeOne(original);

        escaped.Should().StartWith("\"").And.EndWith("\"");
        Unquote(escaped).Should().Be(original);
    }

    /// <summary>Reverse of the MSDN quoting convention — the parse a shell or CreateProcess does.</summary>
    private static string Unquote(string escaped)
    {
        if (escaped.Length < 2 || escaped[0] != '"' || escaped[^1] != '"') return escaped;

        var body = escaped[1..^1];
        var sb = new System.Text.StringBuilder(body.Length);
        for (int i = 0; i < body.Length; i++)
        {
            int backslashes = 0;
            while (i < body.Length && body[i] == Bs) { backslashes++; i++; }

            if (i >= body.Length)
            {
                sb.Append(Bs, backslashes / 2);
            }
            else if (body[i] == '"')
            {
                sb.Append(Bs, backslashes / 2).Append('"');
            }
            else
            {
                sb.Append(Bs, backslashes).Append(body[i]);
            }
        }

        return sb.ToString();
    }

    // ───────────────────── secret redaction and live output ─────────────────────

    [Fact]
    public void BuildCommandLine_CensorsEverySecretInThePreview()
    {
        var launcher = new ProcessLauncher();
        var config = new ProcessLaunchConfig
        {
            JavaPath = "java",
            MainClass = "M",
            JvmArguments = ["-Dlauncher.token=SECRET-TOKEN"],
            GameArguments = ["--accessToken", "SECRET-TOKEN"],
            WorkingDirectory = "/tmp",
            CensorFilter = new Dictionary<string, string>
            {
                ["SECRET-TOKEN"] = "<access_token>",
            },
        };

        var cmd = launcher.BuildCommandLine(config);

        cmd.Should().NotContain("SECRET-TOKEN");
        cmd.Should().Contain("<access_token>");
    }

    [Fact]
    public async Task DebugLog_DoesNotContainAnArgumentSecret()
    {
        if (OperatingSystem.IsWindows())
            return; // /bin/sh is the fixture; Windows launches are covered by the build matrix

        var logger = new CapturingLogger<ProcessLauncher>();
        var launcher = new ProcessLauncher(logger);
        var config = new ProcessLaunchConfig
        {
            JavaPath = "/bin/sh",
            MainClass = "-c",
            JvmArguments = [],
            GameArguments = ["printf 'token=SECRET-TOKEN\\n'"],
            WorkingDirectory = Path.GetTempPath(),
            CensorFilter = new Dictionary<string, string>
            {
                ["SECRET-TOKEN"] = "<access_token>",
            },
        };

        var result = await launcher.RunAsync(config);

        result.ExitCode.Should().Be(0);
        logger.Messages.Should().NotBeEmpty();
        logger.Messages.Should().NotContain(message => message.Contains("SECRET-TOKEN", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OutputProgress_ReceivesLinesBeforeTheProcessExits()
    {
        if (OperatingSystem.IsWindows())
            return; // /bin/sh is the fixture; Windows launches are covered by the build matrix

        var firstLine = new TaskCompletionSource<ProcessOutputLine>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var lines = new ConcurrentQueue<ProcessOutputLine>();
        var sink = new SynchronousProgress<ProcessOutputLine>(line =>
        {
            lines.Enqueue(line);
            if (!line.IsError)
                firstLine.TrySetResult(line);
        });

        var config = new ProcessLaunchConfig
        {
            JavaPath = "/bin/sh",
            MainClass = "-c",
            JvmArguments = [],
            GameArguments = ["printf 'first\\n'; sleep 2; printf 'second\\n' 1>&2"],
            WorkingDirectory = Path.GetTempPath(),
            OutputProgress = sink,
        };

        var run = new ProcessLauncher().RunAsync(config);

        var winner = await Task.WhenAny(firstLine.Task, Task.Delay(TimeSpan.FromSeconds(1)));
        winner.Should().BeSameAs(firstLine.Task,
            "a line must be delivered while the child is still sleeping, not read to EOF first");

        var result = await run;
        result.Stdout.Should().Be("first\n");
        result.Stderr.Should().Be("second\n");
        lines.Should().Contain(line => line.Text == "first" && !line.IsError);
        lines.Should().Contain(line => line.Text == "second" && line.IsError);
    }

    [Fact]
    public async Task OutputSink_AlsoReceivesCensoredText()
    {
        if (OperatingSystem.IsWindows())
            return;

        var lines = new ConcurrentQueue<string>();
        var sink = new SynchronousProgress<ProcessOutputLine>(line => lines.Enqueue(line.Text));
        var config = new ProcessLaunchConfig
        {
            JavaPath = "/bin/sh",
            MainClass = "-c",
            JvmArguments = [],
            GameArguments = ["printf 'token=SECRET-TOKEN\\n'"],
            WorkingDirectory = Path.GetTempPath(),
            OutputProgress = sink,
            CensorFilter = new Dictionary<string, string>
            {
                ["SECRET-TOKEN"] = "<access_token>",
            },
        };

        var result = await new ProcessLauncher().RunAsync(config);

        result.Stdout.Should().NotContain("SECRET-TOKEN");
        lines.Should().ContainSingle().Which.Should().Be("token=<access_token>");
    }

    [Fact]
    public async Task CaptureOutput_False_StillDrainsThePipesButReturnsNoText()
    {
        var launcher = new ProcessLauncher();
        var config = new ProcessLaunchConfig
        {
            JavaPath = "dotnet",
            MainClass = "--version",
            JvmArguments = [],
            GameArguments = [],
            WorkingDirectory = Directory.GetCurrentDirectory(),
            CaptureOutput = false,
        };

        var result = await launcher.RunAsync(config);

        result.ExitCode.Should().Be(0);
        result.Stdout.Should().BeNull();
        result.Stderr.Should().BeNull();
    }

    private sealed class SynchronousProgress<T>(Action<T> onReport) : IProgress<T>
    {
        public void Report(T value) => onReport(value);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Messages.Enqueue(formatter(state, exception));
    }

}
