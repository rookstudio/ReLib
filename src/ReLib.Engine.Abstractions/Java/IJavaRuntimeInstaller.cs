namespace ReLib.Engine.Abstractions.Java;

using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Profiles;

/// <summary>Auto-installs a Java runtime if not already present on the system.</summary>
public interface IJavaRuntimeInstaller
{
    /// <summary>Ensures a Java runtime matching the requirement is available.
    /// Returns the path to the java binary, or null if download/installation failed.</summary>
    Task<string?> EnsureJavaAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default);
}
