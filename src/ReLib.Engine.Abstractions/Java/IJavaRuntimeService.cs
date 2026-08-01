using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Abstractions.Java;

/// <summary>The Java step: makes a Java runtime available, with a single failure semantic.
/// Shared by the launch module (resolve a binary to execute) and the install pipeline
/// (ensure the runtime so its files can be downloaded). Both methods throw
/// <see cref="JavaRuntimeNotFoundException"/> when no runtime is available.</summary>
public interface IJavaRuntimeService
{
    /// <summary>Find a matching runtime without installing anything.
    /// Throws <see cref="JavaRuntimeNotFoundException"/> when none is available.</summary>
    Task<JavaRuntimeResolution> LocateAsync(
        JavaRequirement requirement,
        CancellationToken ct = default);

    /// <summary>Ensure a matching runtime is available, installing it when an installer is
    /// configured. Throws <see cref="JavaRuntimeNotFoundException"/> when none is available.</summary>
    Task<JavaRuntimeResolution> ResolveAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default);
}
