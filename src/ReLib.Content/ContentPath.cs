namespace ReLib.Content;

internal static class ContentPath
{
    /// <summary>Resolves a pack-relative entry path against the game directory, rejecting
    /// absolute paths and any path that escapes the game directory via traversal.</summary>
    public static string ResolveTarget(string gameDirectory, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new ArgumentException("Content entry path is empty.", nameof(relativePath));
        if (Path.IsPathRooted(relativePath))
            throw new ArgumentException($"Content entry path must be relative: '{relativePath}'.", nameof(relativePath));

        var root = Path.GetFullPath(gameDirectory);
        var full = Path.GetFullPath(Path.Combine(root, relativePath));

        if (!full.Equals(root, StringComparison.Ordinal)
            && !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException($"Content entry path escapes the game directory: '{relativePath}'.", nameof(relativePath));
        }

        return full;
    }
}
