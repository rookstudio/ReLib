using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Abstractions.Launch;

namespace ReLib.Engine.Launch.Tiers;

/// <summary>Plain classpath launch. The JVM runs the profile's main class with every library and
/// the client JAR on <c>-cp</c>. Covers vanilla Minecraft, the knot-launcher loaders
/// (Fabric, Quilt), and the LaunchWrapper era (legacy Forge/LiteLoader), which differ only
/// by main class and the libraries they contribute.
///
/// The strategy builds the classpath from the profile's (already rule-filtered) libraries
/// and reports it as a value; the launch module substitutes any <c>${classpath}</c> token
/// that survived placeholder resolution.</summary>
internal class VanillaTierStrategy : ILaunchTierStrategy
{
    /// <summary>The tier this strategy handles (<see cref="LaunchTier.Vanilla"/>).</summary>
    public virtual LaunchTier Tier => LaunchTier.Vanilla;

    /// <summary>Assemble a plain <c>-cp</c> invocation with the profile's main class.</summary>
    public LaunchInvocation Assemble(
        LaunchProfile profile,
        PlaceholderContext context,
        IReadOnlyList<string> jvmArgs,
        IReadOnlyList<string> gameArgs)
    {
        var classpath = BuildClasspath(profile, context);

        var jvm = new List<string>(jvmArgs.Count + 2)
        {
            "-cp",
            classpath,
        };
        jvm.AddRange(jvmArgs);

        // The knot loaders this tier covers (Fabric) need their intermediary mapping — a meta
        // component (net.fabricmc.intermediary) the engine resolves into the profile's libraries
        // and installs like any other. Contributing the loader-specific JVM argument here, at the
        // tier boundary that owns the Fabric/Quilt loaders, means every launcher that launches a
        // Fabric profile through the engine gets a working mapping without duplicating the wiring.
        ApplyFabricMapping(profile, context, jvm);

        return new LaunchInvocation
        {
            MainClass = profile.MainClass,
            JvmArguments = jvm.AsReadOnly(),
            GameArguments = new List<string>(gameArgs).AsReadOnly(),
            Classpath = classpath,
        };
    }

    /// <summary>Adds <c>-Dfabric.mappingPath</c> pointing at the installed intermediary mapping
    /// jar, unless the caller already provided the argument. Applies to both knot loaders this
    /// tier owns — Fabric and its Quilt fork, which share net.fabricmc:intermediary and honour the
    /// same property. Without it the loader logs <c>Mappings not present!</c> and every mod class
    /// load fails.</summary>
    private static void ApplyFabricMapping(
        LaunchProfile profile, PlaceholderContext context, List<string> jvm)
    {
        // Both knot loaders this tier owns carry the same net.fabricmc:intermediary mapping;
        // Quilt is a Fabric-loader fork whose client main class lives under org.quiltmc, so the
        // mapping wiring keys on either loader's launch main class, not on Fabric's alone.
        if (!profile.MainClass.Contains("net.fabricmc", StringComparison.Ordinal)
            && !profile.MainClass.Contains("org.quiltmc", StringComparison.Ordinal))
            return;

        if (jvm.Any(a => a.Contains("fabric.mappingPath", StringComparison.OrdinalIgnoreCase)))
            return;

        var mapping = profile.Libraries.FirstOrDefault(l =>
            l.Name.StartsWith("net.fabricmc:intermediary:", StringComparison.Ordinal));
        if (mapping == null)
            return;

        var librariesDir = context.GamePaths.LibraryDirectory;
        if (librariesDir == null)
            return;

        var mappingPath = Path.Combine(librariesDir, PathUtils.MavenToRelativePath(mapping.Name));
        if (File.Exists(mappingPath))
            jvm.Add($"-Dfabric.mappingPath={mappingPath}");
    }

    /// <summary>Build the classpath string from the profile's libraries and context paths.
    /// Override in subclasses to add custom classpath entries (e.g. jar mods).</summary>
    protected virtual string BuildClasspath(LaunchProfile profile, PlaceholderContext context)
        => ClasspathBuilder.BuildClasspath(profile, context);
}
