namespace ReLib.Samples.ConsoleLauncher.Cli;

/// <summary>Strongly typed CLI options for the reference launcher.</summary>
internal sealed record CliOptions
{
    /// <summary>Minecraft version to resolve (e.g. "1.20.4"). Ignored in <see cref="LaunchMode.List"/> mode.</summary>
    public required string McVersion { get; init; }

    /// <summary>Metadata source kind.</summary>
    public SourceKind Source { get; init; } = SourceKind.Prism;

    /// <summary>Optional loader in "uid:version" format (e.g. "net.fabricmc.fabric-loader:0.16.10").</summary>
    public string? Loader { get; init; }

    /// <summary>JVM max heap (e.g. "2G", "4096M").</summary>
    public string Memory { get; init; } = "2G";

    /// <summary>Window width in pixels.</summary>
    public int? Width { get; init; }

    /// <summary>Window height in pixels.</summary>
    public int? Height { get; init; }

    /// <summary>Start in fullscreen mode.</summary>
    public bool? Fullscreen { get; init; }

    /// <summary>Server address for auto-join.</summary>
    public string? Server { get; init; }

    /// <summary>Server port for auto-join.</summary>
    public ushort? Port { get; init; }

    /// <summary>Shell command to run before the game starts.</summary>
    public string? PreLaunchCommand { get; init; }

    /// <summary>Shell command to run after the game exits.</summary>
    public string? PostExitCommand { get; init; }

    /// <summary>Launch mode: print command or full launch.</summary>
    public LaunchMode Mode { get; init; } = LaunchMode.Launch;

    /// <summary>Show help and exit.</summary>
    public bool PrintHelp { get; init; }
}

/// <summary>Metadata source kind.</summary>
internal enum SourceKind
{
    /// <summary>Meta-launcher (PrismLauncher meta-repository) source. The CLI accepts both "metalauncher" and its legacy alias "prism".</summary>
    Prism,
    Mojang,
    /// <summary>Mojang piston-meta + all upstream loader APIs (Fabric, Quilt, Forge, NeoForge, LiteLoader).</summary>
    Upstream,
}

/// <summary>Launch mode.</summary>
internal enum LaunchMode
{
    /// <summary>Full launch: resolve → install → launch.</summary>
    Launch,
    /// <summary>Resolve only, print the JVM command and exit.</summary>
    Print,
    /// <summary>List available Minecraft versions from the meta index and exit.</summary>
    List,
}
