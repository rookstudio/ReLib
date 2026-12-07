namespace ReLib.Engine;

/// <summary>Resolves untrusted relative paths while keeping them inside a trusted root.</summary>
internal static class SafePath
{
    // A chain longer than this is not a legitimate extraction layout; refusing it prevents a
    // symlink loop from turning containment into an infinite walk.
    private const int MaxLinkDepth = 64;

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    /// <summary>Resolve <paramref name="relativePath"/> under <paramref name="rootPath"/>,
    /// rejecting lexical traversal <em>and</em> an existing symbolic link that would redirect
    /// the write outside the root's real location.</summary>
    public static string ResolveWithinRoot(string rootPath, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        ValidateRelativePath(relativePath);

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var destination = Path.GetFullPath(Path.Combine(root, relativePath));
        EnsureInside(root, destination, relativePath);

        // The lexical check is only half the answer: a symlink inside the root can point anywhere,
        // and an archive can contain the directory that later entries write through. Resolve the
        // root's own link first (a caller may configure a symlinked data directory), then every
        // component from the root to the destination that already exists. A component that is a
        // link must resolve inside that real root. Components that do not exist yet cannot redirect
        // a write; they are checked by the next call once created.
        var realRoot = ResolveFinalPath(root);
        var relative = Path.GetRelativePath(root, destination);
        var current = root;
        foreach (var segment in SplitSegments(relative))
        {
            current = Path.Combine(current, segment);
            if (ReadLink(current) is null)
                continue;

            var resolved = ResolveFinalPath(current);
            EnsureInside(realRoot, resolved, relativePath,
                "resolves outside the extraction root through a symbolic link");
        }

        return destination;
    }

    private static void ValidateRelativePath(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        var normalized = relativePath.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized)
            || (normalized.Length >= 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':'))
        {
            throw new InvalidOperationException($"Absolute archive path is not allowed: {relativePath}");
        }

        // A NUL never reaches a path API as data; reject it here with the same typed failure as
        // every other invalid archive path instead of letting Path.GetFullPath throw ArgumentException.
        if (normalized.Contains('\0', StringComparison.Ordinal))
            throw new InvalidOperationException($"Archive path contains a NUL character: {relativePath}");
    }

    private static void EnsureInside(
        string root, string candidate, string relativePath, string? reason = null)
    {
        var rootPrefix = Path.EndsInDirectorySeparator(root)
            ? root
            : root + Path.DirectorySeparatorChar;

        if (candidate.Equals(root, PathComparison)
            || candidate.StartsWith(rootPrefix, PathComparison))
        {
            return;
        }

        throw new InvalidOperationException(
            $"Path {reason ?? "escapes extraction root"}: {relativePath} resolved to {candidate}");
    }

    /// <summary>Split a normalized relative path into its non-empty segments.</summary>
    private static IEnumerable<string> SplitSegments(string relativePath)
    {
        if (relativePath.Length == 0 || relativePath == ".")
            yield break;

        var start = 0;
        for (var i = 0; i <= relativePath.Length; i++)
        {
            if (i < relativePath.Length && relativePath[i] != Path.DirectorySeparatorChar)
                continue;

            var length = i - start;
            if (length > 0)
            {
                var segment = relativePath.Substring(start, length);
                if (segment is not "." and not "..")
                    yield return segment;
            }
            start = i + 1;
        }
    }

    /// <summary>Read the raw target of an existing symbolic link/reparse point, or null when the
    /// path is not a link (including a path that does not exist).</summary>
    private static string? ReadLink(string path)
    {
        // Try both shapes: a directory link needs DirectoryInfo on Windows, while a dangling
        // symlink is neither File.Exists nor Directory.Exists and only its lstat entry still says
        // it is a link. Every call is a cheap lstat/readlink on Unix; a non-link returns null.
        try
        {
            var link = new FileInfo(path).LinkTarget;
            if (link is not null)
                return link;
        }
        catch (IOException) { /* not a file link; try the directory shape */ }
        catch (UnauthorizedAccessException) { /* same */ }

        try
        {
            return new DirectoryInfo(path).LinkTarget;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Follow every link starting at <paramref name="path"/> until a non-link path is
    /// reached. The returned path is absolute; no I/O is performed beyond the link reads.</summary>
    private static string ResolveFinalPath(string path)
    {
        var current = Path.GetFullPath(path);

        for (var depth = 0; depth < MaxLinkDepth; depth++)
        {
            var link = ReadLink(current);
            if (link is null)
                return current;

            if (link.Length == 0)
                throw new InvalidOperationException($"Symbolic link has an empty target: {current}");

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent))
                throw new InvalidOperationException($"Symbolic link has no parent: {current}");

            current = Path.GetFullPath(Path.Combine(parent, link));
        }

        throw new InvalidOperationException(
            $"Too many symbolic links while resolving a confined path: {path}");
    }
}
