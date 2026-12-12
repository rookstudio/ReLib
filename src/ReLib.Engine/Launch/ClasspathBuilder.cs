namespace ReLib.Engine.Launch;

using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Meta.Abstractions.Libraries;

/// <summary>Builds Java classpath and module-path strings from a resolved LaunchProfile.</summary>
internal static class ClasspathBuilder
{
    /// <summary>Build the classpath string from a PlaceholderContext (used by tier strategies
    /// at invocation time). Uses <see cref="GamePathsPlaceholders.LibraryDirectory"/> and
    /// <see cref="GamePathsPlaceholders.ClientJarPath"/> from the already-resolved context.
    /// Artifacts with a non-.jar extension use the <c>@extension</c> syntax in their
    /// Maven coordinate (e.g. <c>mcp_config@zip</c>) and are resolved correctly by
    /// <see cref="PathUtils.MavenToRelativePath"/>.
    /// <para>Native-only entries are excluded: they publish no main artifact, so the installer
    /// never downloads the JAR their coordinate names and putting it on <c>-cp</c> would name a
    /// file that does not exist. Their <em>natives</em> are extracted into the natives directory
    /// instead and reached through <c>-Djava.library.path</c>.</para></summary>
    public static string BuildClasspath(LaunchProfile profile, PlaceholderContext context)
    {
        var libDir = context.GamePaths.LibraryDirectory
            ?? Path.Combine(context.GamePaths.GameDirectory, "libraries");

        var libPaths = profile.Libraries
            .Where(l => !LibraryPathResolver.IsNativeOnly(l))
            .Select(l => l.LocalPath is { } local
                ? Path.GetFullPath(local)
                : LibraryPathResolver.ResolveLocalPath(l, libDir));

        return context.GamePaths.ClientJarPath != null
            ? string.Join(Path.PathSeparator, libPaths.Append(context.GamePaths.ClientJarPath))
            : string.Join(Path.PathSeparator, libPaths);
    }
}
