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
        if (IsNativeOnly(library))
            return null;
        // A library named only by a Maven coordinate — no explicit URL and no repository — resolves
        // against the standard Mojang libraries host, which is what a bare coordinate means for a
        // Minecraft library (see LibraryEntry.MavenBaseUrl). Vanilla manifests always carry a URL;
        // loader metadata routinely gives coordinate-only entries expecting this default.
        return MavenPathToUrl(MavenRepositories.LibrariesMinecraftNet, library.Name);
    }

    /// <summary>True for an entry that contributes only an extracted native payload, never a
    /// classpath jar: a legacy <c>natives</c> map or a standalone <c>natives-*</c> classifier in
    /// either metadata shape. Such entries stay off the classpath; the legacy native-only shape
    /// also has no main artifact to download. Both callers share this predicate so the two paths
    /// cannot drift apart.</summary>
    internal static bool IsNativeOnly(LibraryEntry library) =>
        NativeClassifierSelection.IsNativeOnly(library);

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
