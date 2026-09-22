using ReLib.Engine.Abstractions.Install;

namespace ReLib.Engine.Abstractions.Java;

using ReLib.Meta.Abstractions.Profiles;

/// <summary>Pluggable source for downloading Java runtime binaries.
/// Each implementation knows how to query a specific provider (Mojang, Adoptium, etc.)
/// and install the runtime to <c>paths.GetRuntimePath()</c>.</summary>
public interface IJavaRuntimeSource
{
    /// <summary>Describe a runtime without downloading an artifact or writing to disk.
    /// Returns null when this source cannot satisfy the requirement.</summary>
    Task<JavaRuntimePlan?> DescribeAsync(
        JavaRequirement requirement,
        CancellationToken ct = default)
        => Task.FromResult<JavaRuntimePlan?>(null);

    /// <summary>Attempt to download and install a Java runtime matching the requirement.
    /// Returns the absolute path to the <c>java</c> binary, or <c>null</c> if this source
    /// cannot satisfy the requirement.</summary>
    Task<string?> TryInstallAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default);
}
