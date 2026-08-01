namespace ReLib.Engine.Launch;

using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Meta.Abstractions.Libraries;

/// <summary>Builds Java classpath and module-path strings from a resolved LaunchProfile.</summary>
public static class ClasspathBuilder
{
    /// <summary>Build the classpath string from a PlaceholderContext (used by tier strategies
    /// at invocation time). Uses <see cref="GamePathsPlaceholders.LibraryDirectory"/> and
    /// <see cref="GamePathsPlaceholders.ClientJarPath"/> from the already-resolved context.
    /// Artifacts with a non-.jar extension use the <c>@extension</c> syntax in their
    /// Maven coordinate (e.g. <c>mcp_config@zip</c>) and are resolved correctly by
    /// <see cref="PathUtils.MavenToRelativePath"/>.</summary>
    public static string BuildClasspath(LaunchProfile profile, PlaceholderContext context)
    {
        var libDir = context.GamePaths.LibraryDirectory
            ?? Path.Combine(context.GamePaths.GameDirectory, "libraries");

        var libPaths = profile.Libraries.Select(l =>
            LibraryPathResolver.ResolveLocalPath(l, libDir));

        return context.GamePaths.ClientJarPath != null
            ? string.Join(Path.PathSeparator, libPaths.Append(context.GamePaths.ClientJarPath))
            : string.Join(Path.PathSeparator, libPaths);
    }
}
