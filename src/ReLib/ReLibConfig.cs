using Microsoft.Extensions.Logging;
using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Java;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Engine.Java.Sources;
using ReLib.Engine.Abstractions.Process;
using ReLib.Engine.Process.Shell;
using ReLib.Meta.Abstractions.Sourcing;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib;

/// <summary>All configurable knobs for ReLib, segregated by bounded context.</summary>
public sealed record ReLibConfig
{
    /// <summary>Metadata source configuration (provider + cache).</summary>
    public MetaConfig Meta { get; init; } = new();

    /// <summary>Network settings (timeout, custom HttpClient).</summary>
    public NetworkConfig Network { get; init; } = new();

    /// <summary>Download settings (concurrency, retries).</summary>
    public InstallConfig Install { get; init; } = new();

    /// <summary>Java runtime settings.</summary>
    public JavaConfig Java { get; init; } = new();

    /// <summary>Launch process and asset settings.</summary>
    public LaunchConfig Launch { get; init; } = new();

    /// <summary>Filesystem path settings.</summary>
    public PathsConfig Paths { get; init; } = new();

    /// <summary>Authentication settings.</summary>
    public AuthConfig Auth { get; init; } = new();

    /// <summary>Logger factory for engine diagnostics. null = no logging.</summary>
    public ILoggerFactory? LoggerFactory { get; init; }
}

/// <summary>Metadata source configuration.</summary>
public sealed record MetaConfig
{
    /// <summary>Metadata source (e.g. MetaLauncherSource, MojangUpstreamSource).</summary>
    public IMetaSource? Source { get; init; }

    /// <summary>Optional disk cache directory for metadata JSON responses.</summary>
    public string? CacheDirectory { get; init; }
}

/// <summary>Network connectivity settings.</summary>
public sealed record NetworkConfig
{
    /// <summary>Custom HttpClient. If null, one is created with HttpTimeout.</summary>
    public HttpClient? HttpClient { get; init; }

    /// <summary>HTTP request timeout. Default 60s.</summary>
    public TimeSpan HttpTimeout { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>Download concurrency and retry settings.</summary>
public sealed record InstallConfig
{
    /// <summary>Max concurrent HTTP downloads for libraries. Default 6.</summary>
    public int MaxConcurrentDownloads { get; init; } = 6;

    /// <summary>Max concurrent asset downloads. Default 8.</summary>
    public int AssetDownloadConcurrency { get; init; } = 8;

    /// <summary>Max concurrent resolution/install tasks. Default 10.</summary>
    public int MaxConcurrentTasks { get; init; } = 10;

    /// <summary>Download retry count. Default 3.</summary>
    public int DownloadRetryCount { get; init; } = 3;
}

/// <summary>Java runtime settings.</summary>
public sealed record JavaConfig
{
    /// <summary>Custom Java locator. If null, default JavaRuntimeLocator is used.</summary>
    public IJavaRuntimeLocator? Locator { get; init; }

    /// <summary>Custom Java runtime download source(s). If null, the default chain
    /// (Mojang → Adoptium) is used. Set to override with specific sources or ordering.</summary>
    public IJavaRuntimeSource? RuntimeSource { get; init; }
}

/// <summary>Launch process, memory, window, and server settings.</summary>
public sealed record LaunchConfig
{
    /// <summary>Custom process launcher. If null, default ProcessLauncher is used.</summary>
    public IProcessLauncher? ProcessLauncher { get; init; }

    /// <summary>Command to run before game launch. Exit code != 0 aborts launch.</summary>
    public string? PreLaunchCommand { get; init; }

    /// <summary>Command to run after game exits.</summary>
    public string? PostExitCommand { get; init; }

    /// <summary>Custom shell command runner. If null, default SystemShellRunner is used.</summary>
    public IShellCommandRunner? ShellCommandRunner { get; init; }

    /// <summary>Custom launch tier strategies. If null, the default table is used
    /// (Vanilla/LaunchWrapper → plain classpath, ModLauncher → module path). Provide your
    /// own tier → strategy table to add a new loader family.</summary>
    public ILaunchTierStrategies? TierStrategies { get; init; }

    /// <summary>JVM memory settings.</summary>
    public MemoryConfig Memory { get; init; } = new();

    /// <summary>Window display settings.</summary>
    public WindowConfig Window { get; init; } = new();

    /// <summary>Minecraft server to auto-join.</summary>
    public ServerConfig Server { get; init; } = new();
}

/// <summary>JVM memory allocation settings.</summary>
public sealed record MemoryConfig
{
    /// <summary>Maximum heap size (e.g. "2G", "4096M"). Applied as -Xmx. null = omit.</summary>
    public string? Maximum { get; init; }

    /// <summary>Initial heap size (e.g. "1G", "512M"). Applied as -Xms. null = omit.</summary>
    public string? Initial { get; init; }
}

/// <summary>Window display settings.</summary>
public sealed record WindowConfig
{
    /// <summary>Window width in pixels. Applied as --width. null = omit.</summary>
    public int? Width { get; init; }

    /// <summary>Window height in pixels. Applied as --height. null = omit.</summary>
    public int? Height { get; init; }

    /// <summary>Start in fullscreen mode. Applied as --fullscreen. null = omit.</summary>
    public bool? Fullscreen { get; init; }
}

/// <summary>Minecraft server to auto-join.</summary>
public sealed record ServerConfig
{
    /// <summary>Server address (hostname or IP). Applied as --server. null = omit.</summary>
    public string? Address { get; init; }

    /// <summary>Server port. Default 25565. Applied as --port. null = omit.</summary>
    public ushort? Port { get; init; }
}

/// <summary>Authentication settings.</summary>
public sealed record AuthConfig
{
    /// <summary>Pre-existing session. If set, Authenticator is not called.</summary>
    public AuthSession? Session { get; init; }

    /// <summary>Authenticator to produce a session. Used only if Session is null.</summary>
    public IAuthenticator? Authenticator { get; init; }
}
