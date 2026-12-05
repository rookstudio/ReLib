namespace ReLib.Meta.Sources.MetaLauncher.Mapping;

/// <summary>Turns a Maven coordinate into the repository-relative path its artifact lives at. The
/// same algorithm the launch pipeline uses to build a classpath entry, kept here so a metadata
/// source can address an artifact's own sidecar files (a <c>.sha1</c> next to the jar) without
/// depending on the engine.</summary>
internal static class MavenPath
{
    /// <param name="coordinate"><c>group:artifact:version[:classifier][@extension]</c>.</param>
    public static string ToRelativePath(string coordinate)
    {
        // An explicit extension rides on the last component ("...:1.20.1-2023@zip"); jar by default.
        var extension = "jar";
        var at = coordinate.IndexOf('@', StringComparison.Ordinal);
        if (at >= 0)
        {
            extension = coordinate[(at + 1)..];
            coordinate = coordinate[..at];
        }

        var parts = coordinate.Split(':');
        if (parts.Length < 3)
            throw new ArgumentException($"Invalid Maven coordinate: {coordinate}", nameof(coordinate));

        var group = parts[0].Replace('.', '/');
        var artifact = parts[1];
        var version = parts[2];
        var classifier = parts.Length >= 4 ? $"-{parts[3]}" : string.Empty;
        return $"{group}/{artifact}/{version}/{artifact}-{version}{classifier}.{extension}";
    }
}
