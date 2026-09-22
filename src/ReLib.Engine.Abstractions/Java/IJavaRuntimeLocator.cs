using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Abstractions.Java;

/// <summary>Result of Java runtime location.</summary>
public sealed record JavaRuntimeResult
{
    /// <summary>Path to Java executable inside the runtime.</summary>
    public required string JavaPath { get; init; }

    /// <summary>Full version string (e.g. "17.0.10", "8.0.402").</summary>
    public required string Version { get; init; }

    /// <summary>Major version parsed from version string.</summary>
    public int MajorVersion { get; init; }
}

/// <summary>Locates Java runtimes on the system.</summary>
public interface IJavaRuntimeLocator
{
    /// <summary>Find any available Java runtime.</summary>
    Task<JavaRuntimeResult?> FindAnyAsync(CancellationToken ct = default);

    /// <summary>Inspect exactly one Java executable, without falling back to another runtime.</summary>
    Task<JavaRuntimeResult?> InspectAsync(
        string javaPath,
        CancellationToken ct = default);

    /// <summary>Find a runtime matching a specific JavaRequirement.</summary>
    Task<JavaRuntimeResult?> FindAsync(JavaRequirement requirement, CancellationToken ct = default);
}
