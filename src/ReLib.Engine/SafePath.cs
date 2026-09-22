namespace ReLib.Engine;

/// <summary>Resolves untrusted relative paths while keeping them inside a trusted root.</summary>
internal static class SafePath
{
    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    public static string ResolveWithinRoot(string rootPath, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        ValidateRelativePath(relativePath);

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var destination = Path.GetFullPath(Path.Combine(root, relativePath));
        var rootPrefix = Path.EndsInDirectorySeparator(root)
            ? root
            : root + Path.DirectorySeparatorChar;

        if (!destination.Equals(root, PathComparison)
            && !destination.StartsWith(rootPrefix, PathComparison))
        {
            throw new InvalidOperationException($"Path escapes extraction root: {relativePath}");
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
    }
}
