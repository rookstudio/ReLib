namespace ReLib.Meta.Abstractions.Profiles;

/// <summary>Final merged launch profile — output of ProfileMerger, input for LaunchExecutor.</summary>
public sealed record LaunchProfile
{
    /// <summary>Java main class to execute.</summary>
    public required string MainClass { get; init; }

    /// <summary>How the game should be launched. Selected from the highest-order component that
    /// declares a tier (a loader overrides the game). Defaults to <see cref="LaunchTier.Vanilla"/>.
    /// The engine's launch strategy dispatches on this.</summary>
    public LaunchTier Tier { get; init; } = LaunchTier.Vanilla;

    /// <summary>Game arguments after placeholder expansion.</summary>
    public IReadOnlyList<string> GameArguments { get; init; } = [];

    /// <summary>JVM arguments after placeholder expansion (includes classpath, -D, -X, -javaagent).</summary>
    public IReadOnlyList<string> JvmArguments { get; init; } = [];

    /// <summary>All resolved launch libraries (deduplicated by Name).</summary>
    public IReadOnlyList<LibraryEntry> Libraries { get; init; } = [];

    /// <summary>Auxiliary libraries needed on disk but not on the launch classpath — e.g. a
    /// loader's installer toolchain. Downloaded during install, consumed by a launch strategy
    /// (ForgeWrapper), never added to -cp/-p. See <see cref="LaunchFragment.InstallerLibraries"/>.</summary>
    public IReadOnlyList<LibraryEntry> InstallerLibraries { get; init; } = [];

    /// <summary>Libraries to place on Java module-path (-p). Empty = no -p. Subset of Libraries.</summary>
    public IReadOnlyList<LibraryEntry> ModuleLibraries { get; init; } = [];

    /// <summary>Merged traits from all components.</summary>
    public IReadOnlySet<string> Traits { get; init; } = new HashSet<string>();

    /// <summary>Asset index (from net.minecraft component).</summary>
    public AssetEntry? AssetIndex { get; init; }

    /// <summary>URL to download the main client JAR (propagated from MetaComponent.MainJarUrl).</summary>
    public string? ClientJarUrl { get; init; }

    /// <summary>SHA-1 of the main client JAR (propagated from MetaComponent.MainJarSha1).</summary>
    public string? ClientJarSha1 { get; init; }

    /// <summary>Byte size of the main client JAR (propagated from MetaComponent.MainJarSize).</summary>
    public long? ClientJarSize { get; init; }

    /// <summary>Java requirement (from net.minecraft component).</summary>
    public JavaRequirement? JavaRequirement { get; init; }

    /// <summary>Java agents from +agents fields.</summary>
    public IReadOnlyList<string> Agents { get; init; } = [];

    /// <summary>The official installer's processor description when this profile needs one.
    /// The install pipeline runs these once; a launch is refused until their key output exists.</summary>
    public Components.InstallerProfile? Installer { get; init; }

    /// <summary>True when the official loader installer's processors must run once before this
    /// profile can launch (Forge/NeoForge 1.13+ from upstream metadata). The executor refuses a
    /// launch unless the caller sets <c>LaunchOptions.AllowPreinstalledLoader</c>; a profile from
    /// the meta-launcher source is false because ForgeWrapper executes the installer at launch.</summary>
    public bool RequiresInstallerProcessing { get; init; }

}
