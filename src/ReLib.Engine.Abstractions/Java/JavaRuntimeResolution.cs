namespace ReLib.Engine.Abstractions.Java;

/// <summary>The outcome of the Java step: the path to the java binary plus the optional
/// manifest component (used by the install pipeline to download the runtime files).</summary>
public sealed record JavaRuntimeResolution
{
    /// <summary>Path to the java executable.</summary>
    public required string JavaPath { get; init; }

    /// <summary>Manifest component (component name + manifest URL), null when unknown
    /// or when the runtime was located rather than installed.</summary>
    public JavaRuntimeInfo? Component { get; init; }
}
