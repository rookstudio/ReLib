namespace ReLib.Engine.Abstractions.Java;

/// <summary>One Java runtime component entry from the Mojang manifest (e.g. "jre-legacy" on "linux").</summary>
public sealed record JavaManifestEntry
{
    /// <summary>Component name (e.g. "jre-legacy", "java-runtime-gamma").</summary>
    public required string Component { get; init; }

    /// <summary>OS name (e.g. "linux", "windows", "osx").</summary>
    public required string Os { get; init; }

    /// <summary>URL to the file manifest that lists all files in this runtime.</summary>
    public string? ManifestUrl { get; init; }

    /// <summary>Version name (optional, e.g. "1.0.1").</summary>
    public string? VersionName { get; init; }
}
