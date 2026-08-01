namespace ReLib.Engine.Abstractions.Java;

/// <summary>One file in a Java runtime manifest (bin/java, lib/rt.jar, etc.).</summary>
public sealed record JavaFileEntry
{
    /// <summary>Relative path within the runtime directory (e.g. "bin/java", "lib/rt.jar").</summary>
    public required string Name { get; init; }

    /// <summary>Download URL for the file.</summary>
    public required string Url { get; init; }

    /// <summary>SHA-1 hash of the file.</summary>
    public string? Sha1 { get; init; }

    /// <summary>File size in bytes.</summary>
    public long Size { get; init; }

    /// <summary>True if the file should be executable (e.g. bin/java, bin/javaw).</summary>
    public bool Executable { get; init; }
}
