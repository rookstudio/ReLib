using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Install;
using ReLib.Engine.Abstractions.Java;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Java;

/// <summary>The Java step: makes a Java runtime available with a single failure semantic.
/// Resolve → install (when configured) → locate → <see cref="JavaRuntimeNotFoundException"/>.
/// The manifest-component lookup is best-effort — the runtime path is the primary contract,
/// the component is only used by the install pipeline to download runtime files.</summary>
internal sealed class JavaRuntimeService : IJavaRuntimeService
{
    private readonly IJavaRuntimeLocator _locator;
    private readonly IJavaRuntimeInstaller? _installer;
    private readonly IJavaRuntimeManifestResolver? _manifestResolver;
    private readonly IJavaRuntimeSource? _source;
    private readonly ILogger? _logger;

    /// <param name="locator">Locator for already-installed runtimes.</param>
    /// <param name="installer">Optional installer used by ResolveAsync; null = locate-only.</param>
    /// <param name="manifestResolver">Optional resolver for the Java manifest component.</param>
    /// <param name="source">Optional managed runtime source used for pure descriptions.</param>
    /// <param name="logger">Optional logger.</param>
    public JavaRuntimeService(
        IJavaRuntimeLocator locator,
        IJavaRuntimeInstaller? installer = null,
        IJavaRuntimeManifestResolver? manifestResolver = null,
        IJavaRuntimeSource? source = null,
        ILogger<JavaRuntimeService>? logger = null)
    {
        _locator = locator ?? throw new ArgumentNullException(nameof(locator));
        _installer = installer;
        _manifestResolver = manifestResolver;
        _source = source;
        _logger = logger;
    }

    /// <summary>Describe a managed runtime without downloading artifacts or writing to disk.</summary>
    public async Task<JavaRuntimePlan> DescribeAsync(
        JavaRequirement requirement,
        CancellationToken ct = default)
    {
        if (_source == null)
            throw new JavaRuntimeNotFoundException("No managed Java runtime source is configured.");

        var plan = await _source.DescribeAsync(requirement, ct).ConfigureAwait(false);
        return plan ?? throw new JavaRuntimeNotFoundException(
            $"No managed Java runtime matching '{requirement}' is available.");
    }

    /// <summary>Locate an already-installed runtime; throws if none matches.</summary>
    public async Task<JavaRuntimeResolution> LocateAsync(
        JavaRequirement requirement,
        CancellationToken ct = default)
    {
        var found = await _locator.FindAsync(requirement, ct).ConfigureAwait(false);
        if (found != null)
            return new JavaRuntimeResolution { JavaPath = found.JavaPath };

        throw new JavaRuntimeNotFoundException(
            $"No Java runtime matching '{requirement}' is installed.");
    }

    /// <summary>Inspect one explicit runtime and require it to satisfy the requirement.</summary>
    public async Task<JavaRuntimeResolution> InspectAsync(
        string javaPath,
        JavaRequirement requirement,
        CancellationToken ct = default)
    {
        var found = await _locator.InspectAsync(javaPath, ct).ConfigureAwait(false);
        if (found is null)
            throw new JavaRuntimeNotFoundException(
                $"Java runtime '{javaPath}' could not be verified from its release manifest.");

        if (requirement.MajorVersions.Count > 0
            && !requirement.MajorVersions.Contains(found.MajorVersion))
        {
            throw new JavaRuntimeNotFoundException(
                $"Java runtime '{found.JavaPath}' is major {found.MajorVersion}; the profile requires "
                + $"{string.Join(" or ", requirement.MajorVersions)}.");
        }

        return new JavaRuntimeResolution { JavaPath = found.JavaPath };
    }

    /// <summary>Ensure a runtime is available (install if needed), returning its path + component.</summary>
    public async Task<JavaRuntimeResolution> ResolveAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default)
    {
        string? javaPath = null;
        if (_installer != null)
        {
            javaPath = await _installer.EnsureJavaAsync(
                requirement, paths, fileProgress, byteProgress, ct).ConfigureAwait(false);
        }
        else
        {
            var found = await _locator.FindAsync(requirement, ct).ConfigureAwait(false);
            javaPath = found?.JavaPath;
        }

        if (javaPath == null)
            throw new JavaRuntimeNotFoundException(
                $"No Java runtime matching '{requirement}' is installed or installable.");

        var component = await ResolveComponentAsync(requirement, ct).ConfigureAwait(false);

        return new JavaRuntimeResolution { JavaPath = javaPath, Component = component };
    }

    private async Task<JavaRuntimeInfo?> ResolveComponentAsync(
        JavaRequirement requirement, CancellationToken ct)
    {
        if (_manifestResolver == null)
            return null;

        var componentName = requirement.ComponentName ?? "jre-legacy";
        try
        {
            return await _manifestResolver.FindComponentAsync(componentName, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex,
                "Failed to resolve Java runtime manifest component '{Component}'", componentName);
            return null;
        }
    }
}
