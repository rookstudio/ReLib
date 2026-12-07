using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Process.Shell;

namespace ReLib;

/// <summary>
/// Structural, immutable configuration for a <see cref="ReLibClient"/>.
/// Fixed at construction time — the caller rebuilds the client when these change.
/// Per-operation knobs (install concurrency, launch memory/window/hooks) live in
/// <see cref="ReLib.Engine.Abstractions.Install.InstallOptions"/> /
/// <see cref="ReLib.Engine.Abstractions.Launch.LaunchOptions"/> and are read per call.
/// </summary>
public sealed record ReLibClientOptions
{
    /// <summary>Metadata source configuration (provider + cache).</summary>
    public MetaConfig Meta { get; init; } = new();

    /// <summary>Java runtime settings.</summary>
    public JavaConfig Java { get; init; } = new();

    /// <summary>Launch pipeline infrastructure (process launcher, shell runner, tier table).</summary>
    public LaunchPipelineConfig Launch { get; init; } = new();

    /// <summary>Authentication settings (session or authenticator).</summary>
    public AuthConfig Auth { get; init; } = new();

    /// <summary>Official loader-installer settings.</summary>
    public InstallerConfig Installer { get; init; } = new();

    /// <summary>Custom HttpClient. If null, the client owns one with a 60s default timeout.</summary>
    public HttpClient? HttpClient { get; init; }

    /// <summary>Logger factory for engine diagnostics. null = no logging.</summary>
    public ILoggerFactory? LoggerFactory { get; init; }
}

/// <summary>
/// Structural launch-pipeline infrastructure for a <see cref="ReLibClient"/>.
/// Per-launch values (memory, window, server, pre/post hooks) are per-call
/// <see cref="LaunchOptions"/> — they are not baked here.
/// </summary>
public sealed record LaunchPipelineConfig
{
    /// <summary>Custom process launcher. If null, default ProcessLauncher is used.</summary>
    public IProcessLauncher? ProcessLauncher { get; init; }

    /// <summary>Custom shell command runner. If null, default SystemShellRunner is used.</summary>
    public IShellCommandRunner? ShellCommandRunner { get; init; }

    /// <summary>Custom launch tier strategies. If null, the default table is used
    /// (Vanilla/LaunchWrapper → plain classpath, ModLauncher → module path). Provide your
    /// own tier → strategy table to add a new loader family.</summary>
    public ILaunchTierStrategies? TierStrategies { get; init; }
}

/// <summary>Infrastructure for running official loader installer processors. The defaults run a
/// separate Java process; a launcher that supervises processes can replace the runner.</summary>
public sealed record InstallerConfig
{
    /// <summary>Custom processor runner. Null uses the built-in Java process runner.</summary>
    public ReLib.Engine.Abstractions.Install.IInstallerProcessorRunner? ProcessorRunner { get; init; }
}
