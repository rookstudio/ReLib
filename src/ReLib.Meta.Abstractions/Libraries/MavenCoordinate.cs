namespace ReLib.Meta.Abstractions.Libraries;

/// <summary>The one place a Maven coordinate becomes a path or gains a classifier.
///
/// <para>A coordinate is <c>group:artifact:version[:classifier][@extension]</c>. Two things read it:
/// the install pipeline, which decides where an artifact is written, and the launch pipeline, which
/// decides where the JVM looks for it. They must agree exactly — a divergence produces a complete
/// install the game cannot start — so both go through this single implementation rather than keeping
/// copies that can drift.</para></summary>
public static class MavenCoordinate
{
    /// <summary>The relative path an artifact with this coordinate lands at, under a libraries
    /// directory: <c>group/artifact/version/artifact-version[-classifier].extension</c>. The group's
    /// dots become slashes; the extension defaults to <c>jar</c> unless the coordinate carries an
    /// explicit <c>@extension</c> on its final component (e.g. <c>…:1.20.1-2023@zip</c>).</summary>
    /// <param name="coordinate"><c>group:artifact:version[:classifier][@extension]</c>.</param>
    /// <exception cref="System.ArgumentException">The coordinate has fewer than three
    /// <c>:</c>-separated components.</exception>
    public static string ToRelativePath(string coordinate)
    {
        System.ArgumentNullException.ThrowIfNull(coordinate);
        var extension = "jar";
        var at = coordinate.IndexOf('@', System.StringComparison.Ordinal);
        if (at >= 0)
        {
            extension = coordinate[(at + 1)..];
            coordinate = coordinate[..at];
        }

        if (!IsSafeSegment(extension, allowExtension: true))
            throw new System.ArgumentException($"Invalid Maven extension: {extension}");

        var parts = coordinate.Split(':');
        if (parts.Length < 3)
            throw new System.ArgumentException($"Invalid Maven coordinate: {coordinate}");

        if (!IsSafeSegment(parts[0], allowExtension: false)
            || !IsSafeSegment(parts[1], allowExtension: false)
            || !IsSafeSegment(parts[2], allowExtension: false)
            || (parts.Length >= 4 && !IsSafeSegment(parts[3], allowExtension: false)))
        {
            throw new System.ArgumentException($"Unsafe Maven coordinate: {coordinate}");
        }

        var group = parts[0].Replace('.', '/');
        var artifact = parts[1];
        var version = parts[2];
        var classifier = parts.Length >= 4 ? $"-{parts[3]}" : string.Empty;
        return $"{group}/{artifact}/{version}/{artifact}-{version}{classifier}.{extension}";
    }

    /// <summary>The same coordinate with <paramref name="classifier"/> as its fourth component
    /// (<c>group:artifact:version:classifier</c>), the way a native or otherwise-classified artifact
    /// is named. A coordinate that is not already <c>group:artifact:version</c> simply gains the
    /// classifier as a trailing component.</summary>
    public static string WithClassifier(string coordinate, string classifier)
    {
        System.ArgumentNullException.ThrowIfNull(coordinate);
        System.ArgumentNullException.ThrowIfNull(classifier);
        if (!IsSafeSegment(classifier, allowExtension: false))
            throw new System.ArgumentException($"Unsafe Maven classifier: {classifier}");

        var parts = coordinate.Split(':');
        return parts.Length >= 3
            ? $"{parts[0]}:{parts[1]}:{parts[2]}:{classifier}"
            : $"{coordinate}:{classifier}";
    }

    // Maven coordinates come from remote metadata. Slash, backslash, NUL and dot segments are
    // never valid there and would let a coordinate steer a filesystem write outside its root.
    private static bool IsSafeSegment(string segment, bool allowExtension) =>
        segment.Length > 0
        && segment is not "." and not ".."
        && segment.IndexOfAny(['/', '\\', '\0']) < 0
        && (allowExtension || segment.IndexOf('@', System.StringComparison.Ordinal) < 0);
}
