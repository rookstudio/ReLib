using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Abstractions.Launch;

namespace ReLib.Engine.Launch.Tiers;

/// <summary>ModLauncher/BootstrapLauncher era (modern Forge 1.17+, NeoForge), driven through
/// ForgeWrapper — the same mechanism PrismLauncher/MultiMC use.
///
/// Unlike the plain classpath tier, this strategy:
/// <list type="bullet">
///   <item>puts module-pathed libraries on <c>-p</c> instead of <c>-cp</c> when the profile
///   declares <see cref="LaunchProfile.ModuleLibraries"/>,</item>
///   <item>keeps every library plus the client JAR on <c>-cp</c>,</item>
///   <item>reports the module path as a value so the launch module substitutes any
///   <c>${module_path}</c> token that survived placeholder resolution.</item>
/// </list>
///
/// Loader-specific flags (--add-opens, --add-exports, -D system properties) are NOT hardcoded
/// here — they come from the profile's <see cref="LaunchProfile.JvmArguments"/>, contributed
/// by the metadata source's mapper at merge time. A new loader needs only a new mapper, never
/// a new strategy or edits to this one.</summary>
internal sealed class ModLauncherTierStrategy : ILaunchTierStrategy
{
    /// <summary>The tier this strategy handles (<see cref="LaunchTier.ModLauncher"/>).</summary>
    public LaunchTier Tier => LaunchTier.ModLauncher;

    /// <summary>Assemble a module-path + classpath invocation (ForgeWrapper main class).</summary>
    public LaunchInvocation Assemble(
        LaunchProfile profile,
        PlaceholderContext context,
        IReadOnlyList<string> jvmArgs,
        IReadOnlyList<string> gameArgs)
    {
        var classpath = BuildClasspath(profile, context);
        var modulePath = BuildModulePath(profile, context);

        var jvm = new List<string>(jvmArgs.Count + 4);

        // Module path — when module libraries are present, use --module-path before classpath
        // so the Java module layer takes precedence for those libraries.
        if (modulePath != null)
        {
            jvm.Add("-p");
            jvm.Add(modulePath);
        }

        // Classpath: always present for non-module libraries and the client JAR.
        jvm.Add("-cp");
        jvm.Add(classpath);

        jvm.AddRange(jvmArgs);

        // Main class comes from the profile — the metadata source already picked the right one.
        return new LaunchInvocation
        {
            MainClass = profile.MainClass,
            JvmArguments = jvm.AsReadOnly(),
            GameArguments = new List<string>(gameArgs).AsReadOnly(),
            Classpath = classpath,
            ModulePath = modulePath,
        };
    }

    /// <summary>Build the classpath string from the profile's (rule-filtered) libraries.
    /// Uses <see cref="ClasspathBuilder"/> for consistency with other tier strategies.</summary>
    private static string BuildClasspath(LaunchProfile profile, PlaceholderContext context)
        => ClasspathBuilder.BuildClasspath(profile, context);

    /// <summary>Build the module-path string or return null when no module libraries are declared.
    /// Module libraries are a subset of the profile's libraries that go on <c>-p</c>.</summary>
    private static string? BuildModulePath(LaunchProfile profile, PlaceholderContext context)
    {
        if (profile.ModuleLibraries.Count == 0)
            return null;

        var libDir = context.GamePaths.LibraryDirectory
            ?? Path.Combine(context.GamePaths.GameDirectory, "libraries");

        var paths = profile.ModuleLibraries
            .Select(l => LibraryPathResolver.ResolveLocalPath(l, libDir));

        return string.Join(Path.PathSeparator, paths);
    }
}
