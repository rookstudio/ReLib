using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Abstractions.Java;

/// <summary>The Java step: makes a Java runtime available, with a single failure semantic.
/// Shared by the launch module (resolve a binary to execute) and the install pipeline
/// (ensure the runtime so its files can be downloaded). All methods throw
/// <see cref="JavaRuntimeNotFoundException"/> when no compatible runtime is available.</summary>
public interface IJavaRuntimeService
{
    /// <summary>Describe a managed runtime without downloading artifacts or writing to disk.
    /// Throws <see cref="JavaRuntimeNotFoundException"/> when no configured source can produce a
    /// complete, verified plan.</summary>
    Task<JavaRuntimePlan> DescribeAsync(
        JavaRequirement requirement,
        CancellationToken ct = default)
        => Task.FromException<JavaRuntimePlan>(new JavaRuntimeNotFoundException(
            "This Java runtime service does not support pure managed-runtime descriptions."));

    /// <summary>Find a matching runtime without installing anything.
    /// Throws <see cref="JavaRuntimeNotFoundException"/> when none is available.</summary>
    Task<JavaRuntimeResolution> LocateAsync(
        JavaRequirement requirement,
        CancellationToken ct = default);

    /// <summary>Inspect one explicit runtime and require it to match. Unlike location, this never
    /// selects another executable. Throws <see cref="JavaRuntimeNotFoundException"/> when the target
    /// cannot be verified or is incompatible.</summary>
    Task<JavaRuntimeResolution> InspectAsync(
        string javaPath,
        JavaRequirement requirement,
        CancellationToken ct = default);

    /// <summary>Ensure a matching runtime is available, installing one when an installer is
    /// configured. Throws <see cref="JavaRuntimeNotFoundException"/> when none is available.</summary>
    Task<JavaRuntimeResolution> ResolveAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default);
}
