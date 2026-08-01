namespace ReLib.Meta.Abstractions.Profiles;

/// <summary>Java version requirement.</summary>
public sealed record JavaRequirement
{
    /// <summary>Required major version(s) from compatibleJavaMajors array.</summary>
    public IReadOnlyList<int> MajorVersions { get; init; } = [];

    /// <summary>Compatible Java name from compatibleJavaName (e.g. "jre-legacy", "java-runtime-gamma").</summary>
    public string? ComponentName { get; init; }
}
