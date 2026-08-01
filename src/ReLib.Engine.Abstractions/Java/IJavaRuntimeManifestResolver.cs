namespace ReLib.Engine.Abstractions.Java;

/// <summary>Resolves Mojang Java runtime manifests: component listings per OS
/// and per-file listings for a specific component.</summary>
public interface IJavaRuntimeManifestResolver
{
    /// <summary>Gets available Java runtime entries for the current operating system.</summary>
    Task<List<JavaManifestEntry>> GetRuntimesForCurrentOSAsync(CancellationToken ct = default);

    /// <summary>Gets available Java runtime entries for a specific OS name.</summary>
    Task<List<JavaManifestEntry>> GetRuntimesForOSAsync(string os, CancellationToken ct = default);

    /// <summary>Finds a component by name and returns its runtime info (manifest URL).
    /// Returns null when the component is unknown or has no downloadable manifest.</summary>
    Task<JavaRuntimeInfo?> FindComponentAsync(string componentName, CancellationToken ct = default);

    /// <summary>Fetch the file listing for a specific component manifest URL.</summary>
    Task<List<JavaFileEntry>> GetFilesAsync(string manifestUrl, CancellationToken ct = default);
}
