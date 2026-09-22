using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Java.Sources;
using ReLib.Engine.Abstractions.Java;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Java;

/// <summary>Ensures a compatible Java runtime is available.
/// Priority: locator (local) → configured runtime source(s) → fallback locator.
/// All dependencies are required — defaults live in the composition root
/// (ReLibClientFactory), not here.</summary>
internal sealed class JavaRuntimeInstaller : IJavaRuntimeInstaller
{
    private readonly IJavaRuntimeLocator _locator;
    private readonly IJavaRuntimeSource _source;
    private readonly ILogger? _logger;

    /// <param name="locator">Locator for already-installed runtimes.</param>
    /// <param name="source">Runtime source to install from when none is located.</param>
    /// <param name="logger">Optional logger.</param>
    public JavaRuntimeInstaller(
        IJavaRuntimeLocator locator,
        IJavaRuntimeSource source,
        ILogger<JavaRuntimeInstaller>? logger = null)
    {
        _locator = locator ?? throw new ArgumentNullException(nameof(locator));
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _logger = logger;
    }

    /// <summary>Return a compatible runtime path, installing one if necessary.</summary>
    public async Task<string?> EnsureJavaAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default)
    {
        // 1. Try to find an already-installed Java matching the requirement
        var existing = await _locator.FindAsync(requirement, ct).ConfigureAwait(false);
        if (existing != null)
            return existing.JavaPath;

        // 2. Try configured runtime source(s)
        try
        {
            var javaPath = await _source.TryInstallAsync(
                requirement, paths, fileProgress, byteProgress, ct)
                .ConfigureAwait(false);

            if (javaPath != null)
                return javaPath;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Java runtime source failed to install; falling back to system Java.");
            // Source failed — fall through to fallback
        }

        // 3. One last requirement-aware lookup in case installation exposed a runtime indirectly.
        var fallback = await _locator.FindAsync(requirement, ct).ConfigureAwait(false);
        return fallback?.JavaPath;
    }
}
