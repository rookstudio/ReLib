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
public class VanillaTierStrategy : ILaunchTierStrategy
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

        return new LaunchInvocation
        {
            MainClass = profile.MainClass,
            JvmArguments = jvm.AsReadOnly(),
            GameArguments = new List<string>(gameArgs).AsReadOnly(),
            Classpath = classpath,
        };
    }

    /// <summary>Build the classpath string from the profile's libraries and context paths.
    /// Override in subclasses to add custom classpath entries (e.g. jar mods).</summary>
    protected virtual string BuildClasspath(LaunchProfile profile, PlaceholderContext context)
        => ClasspathBuilder.BuildClasspath(profile, context);
}
