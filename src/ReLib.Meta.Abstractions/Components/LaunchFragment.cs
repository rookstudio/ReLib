namespace ReLib.Meta.Abstractions.Components;

/// <summary>Launch contribution from one component. ProfileMerger merges these into LaunchProfile.</summary>
public sealed record LaunchFragment
{
    /// <summary>Main class for the Java process.</summary>
    public string? MainClass { get; init; }

    /// <summary>How this component expects to be launched. A launch strategy in the engine
    /// dispatches on this; null means the component does not care (e.g. a pure patch).</summary>
    public LaunchTier? Tier { get; init; }

    /// <summary>Legacy flat minecraftArguments (all meta-launcher versions, also Forge/NeoForge).
    /// Contains ${placeholders} that PlaceholderResolver expands.</summary>
    public string? LegacyArguments { get; init; }

    /// <summary>Structured game arguments (from arguments.game, 1.13+).
    /// Each entry carries optional OS/feature rules that are evaluated at merge time.
    /// PlaceholderResolver processes the resolved values.</summary>
    public IReadOnlyList<RuledArgument> GameArguments { get; init; } = [];

    /// <summary>Structured JVM arguments (from arguments.jvm, 1.13+).</summary>
    public IReadOnlyList<RuledArgument> JvmArguments { get; init; } = [];

    /// <summary>Libraries contributed by this component that belong on the launch classpath
    /// (or module-path). These are the jars the running game/loader needs.</summary>
    public IReadOnlyList<LibraryEntry> Libraries { get; init; } = [];

    /// <summary>Auxiliary libraries a loader needs available on disk but NOT on the launch
    /// classpath — e.g. Forge's installer processor toolchain (binarypatcher, installertools,
    /// ForgeAutoRenamingTool) and the installer JAR itself. They are downloaded so a launch
    /// strategy (e.g. ForgeWrapper) can run the installer, but never added to -cp/-p directly.
    /// In meta-launcher metadata this maps to <c>mavenFiles</c> tooling.</summary>
    public IReadOnlyList<LibraryEntry> InstallerLibraries { get; init; } = [];

    /// <summary>Libraries to place on Java module-path (-p). Empty = no -p. Subset of Libraries.</summary>
    public IReadOnlyList<LibraryEntry> ModuleLibraries { get; init; } = [];

    /// <summary>+tweakers (LiteLoader, Forge launchwrapper). Adds --tweakClass to game args.</summary>
    public IReadOnlyList<string> Tweakers { get; init; } = [];

    /// <summary>+agents (Forge ModLauncher, NeoForge). Adds Java agents.</summary>
    public IReadOnlyList<string> Agents { get; init; } = [];

    /// <summary>Launch target for ModLauncher era (e.g. "forgeclient").</summary>
    public string? LaunchTarget { get; init; }

    /// <summary>The official installer's processor description when this component needs one
    /// (Forge/NeoForge 1.13+ from upstream metadata). Null for loaders whose profile is directly
    /// launchable (vanilla, Fabric, Quilt, legacy Forge) and for meta-launcher profiles that launch
    /// through ForgeWrapper instead.</summary>
    public InstallerProfile? Installer { get; init; }

    /// <summary>True when this loader's official installer must run its processors once before
    /// the profile can start (Forge/NeoForge 1.13+ consumed from upstream metadata). The meta-launcher
    /// mapper leaves this false because its curated profiles launch through ForgeWrapper, which runs
    /// the installer in-process; <c>UpstreamLoaderSource</c> sets it because ReLib does not execute
    /// processors. The launch pipeline refuses such a profile unless the caller states the installer
    /// already ran.</summary>
    public bool RequiresInstallerProcessing { get; init; }
}
