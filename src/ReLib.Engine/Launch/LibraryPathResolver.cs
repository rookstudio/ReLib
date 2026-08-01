namespace ReLib.Engine.Launch;

using ReLib.Meta.Abstractions.Libraries;


internal static class LibraryPathResolver
{
    /// <summary>Resolve the download URL for a library entry.
    /// Returns <c>null</c> only when the library is a native-only artifact
    /// (no main JAR published — identified by having <see cref="LibraryEntry.Natives"/>
    /// but neither <see cref="LibraryEntry.Url"/> nor <see cref="LibraryEntry.MavenBaseUrl"/>).
    /// Throws <see cref="InvalidOperationException"/> when a library has no URL
    /// but is not a native-only artifact — this indicates a metadata configuration defect
    /// that should fail fast rather than silently dropping a classpath entry.</summary>
    internal static string? ResolveUrl(LibraryEntry library)
    {
        if (library.Url != null)
            return library.Url;
        if (library.MavenBaseUrl != null)
            return MavenPathToUrl(library.MavenBaseUrl, library.Name);
        // Native-only artifacts (jinput-platform, lwjgl-platform) have no main JAR URL.
        // This is valid — skip resolution.
        if (library.Natives != null)
            return null;
        throw new InvalidOperationException(
            $"Cannot resolve URL for library {library.Name}: no Url or MavenBaseUrl and not a native-only artifact.");
    }

    internal static string ResolveLocalPath(LibraryEntry library, string librariesDir)
    {
        return Path.Combine(librariesDir, MavenToRelativePath(library.Name));
    }

    /// <summary>Find the installer JAR path from a list of installer libraries.
    /// The installer JAR is identified by its Maven coordinate carrying a classifier
    /// that matches <paramref name="classifierPredicate"/>. Default heuristic:
    /// any library whose name contains <c>:installer</c>.</summary>
    internal static string? ResolveInstallerJarPath(
        IReadOnlyList<LibraryEntry> installerLibraries,
        string? libraryDirectory,
        Func<LibraryEntry, bool>? classifierPredicate = null)
    {
        if (libraryDirectory == null || installerLibraries.Count == 0)
            return null;

        classifierPredicate ??= static l => l.Name.Contains(":installer", StringComparison.OrdinalIgnoreCase);

        var installer = installerLibraries.FirstOrDefault(classifierPredicate);
        if (installer == null)
            return null;

        return Path.GetFullPath(ResolveLocalPath(installer, libraryDirectory));
    }

    internal static string MavenToRelativePath(string mavenCoordinate) =>
        PathUtils.MavenToRelativePath(mavenCoordinate);

    private static string MavenPathToUrl(string baseUrl, string name)
    {
        var relative = MavenToRelativePath(name);
        return $"{baseUrl.TrimEnd('/')}/{relative}";
    }
}
