namespace ReLib.Engine.Abstractions.Java;

/// <summary>Resolved Java runtime information passed between the installer and extractor.</summary>
public sealed record JavaRuntimeInfo
{
    /// <summary>Component name (e.g. "jre-legacy", "java-runtime-gamma").</summary>
    public required string ComponentName { get; init; }

    /// <summary>URL to the file manifest for this component.</summary>
    public required string ManifestUrl { get; init; }
}
