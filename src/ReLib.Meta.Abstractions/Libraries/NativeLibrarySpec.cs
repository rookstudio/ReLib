namespace ReLib.Meta.Abstractions.Libraries;

/// <summary>Native library per-OS classifier mapping.</summary>
public sealed record NativeLibrarySpec
{
    /// <summary>OS → classifier mapping, e.g. {"linux": "natives-linux", "windows": "natives-windows-${arch}"}</summary>
    public required IReadOnlyDictionary<string, string> Natives { get; init; }

    /// <summary>The classifier this spec publishes for the current platform, or null when it names
    /// none. Convenience over <see cref="ResolveClassifier(string)"/> for <see cref="Platform.OsName"/>.</summary>
    public string? ResolveClassifier() => ResolveClassifier(Platform.OsName);

    /// <summary>The classifier this spec publishes for <paramref name="osName"/>, or null when it
    /// names none.
    ///
    /// <para>An exact variant name is tried before its family, because metadata uses both: an ARM
    /// build keys on <c>linux-arm64</c> alone, while everything published before those ports keys on
    /// the family <c>linux</c> (see <see cref="Platform.OsFamily"/>). A <c>${arch}</c> placeholder is
    /// filled with the current process bitness, which is the only form
    /// <c>natives-windows-${arch}</c> ever takes.</para></summary>
    /// <param name="osName">OS name to resolve for, in <see cref="Platform.OsName"/> form.</param>
    public string? ResolveClassifier(string osName)
    {
        ArgumentNullException.ThrowIfNull(osName);
        if (Natives.Count == 0)
            return null;

        if (!Natives.TryGetValue(osName, out var classifier))
        {
            var family = Platform.OsFamily(osName);
            if (family == osName || !Natives.TryGetValue(family, out classifier))
                return null;
        }

        if (classifier is null)
            return null;

        var arch = Environment.Is64BitOperatingSystem ? "64" : "32";
        return classifier.Replace("${arch}", arch, StringComparison.Ordinal);
    }
}
