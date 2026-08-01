namespace ReLib.Meta.Abstractions.Components;

/// <summary>
/// The launch mechanism a component's main class belongs to. This is the axis Minecraft
/// launching actually varies along, and it is what an engine launch strategy dispatches on.
/// A metadata source classifies each component; the merged profile takes the tier of the
/// highest-order component that declares one (loaders override the game).
/// </summary>
public enum LaunchTier
{
    /// <summary>
    /// Plain classpath launch: the JVM runs <c>MainClass</c> with all libraries and the client
    /// JAR on <c>-cp</c>. Covers vanilla Minecraft and the knot-launcher loaders (Fabric, Quilt)
    /// which differ only by main class and extra libraries.
    /// </summary>
    Vanilla,

    /// <summary>
    /// LaunchWrapper era (legacy Forge/LiteLoader, MC 1.12.2 and earlier). Plain classpath with
    /// <c>net.minecraft.launchwrapper.Launch</c> as main class and one or more <c>--tweakClass</c>
    /// game arguments. No Java module system involvement.
    /// </summary>
    LaunchWrapper,

    /// <summary>
    /// ModLauncher/BootstrapLauncher era (modern Forge 1.17+, NeoForge). Uses the Java module
    /// system and requires the Forge installer's processors to run once to produce the patched
    /// client JAR before <c>cpw.mods.bootstraplauncher.BootstrapLauncher</c> can start. In meta-launcher
    /// metadata this is driven by ForgeWrapper, which runs the installer at launch time.
    /// </summary>
    ModLauncher,
}
