namespace ReLib.Meta.Abstractions.Components;

/// <summary>Declared dependency on another component.</summary>
public sealed record MetaRequirement
{
    /// <summary>Required component UID (e.g. "net.minecraft"). Always present.</summary>
    public required string Uid { get; init; }

    /// <summary>Exact version constraint. Component A requires Component B version == equals.</summary>
    public string? ExactVersion { get; init; }

    /// <summary>Recommended version constraint. Preferred if available.</summary>
    public string? Suggests { get; init; }

    /// <summary>Compatible version range (rarely used).</summary>
    public string? Compatible { get; init; }

    /// <summary>Recommended version (mutually exclusive with equals/suggests in meta-launcher format).</summary>
    public string? Recommends { get; init; }
}
