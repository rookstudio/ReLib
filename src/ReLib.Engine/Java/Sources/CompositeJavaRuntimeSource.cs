using Microsoft.Extensions.Logging;
using ReLib.Engine.Abstractions.Install;
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Engine.Java;

using ReLib.Engine.Abstractions.Java;
namespace ReLib.Engine.Java.Sources;

/// <summary>Chains multiple <see cref="IJavaRuntimeSource"/> instances in order.
/// Each source is tried in sequence; the first non-null result wins.</summary>
internal sealed class CompositeJavaRuntimeSource : IJavaRuntimeSource
{
    private readonly IReadOnlyList<IJavaRuntimeSource> _sources;
    private readonly ILogger? _logger;

    /// <param name="sources">Sources to chain, in priority order.</param>
    public CompositeJavaRuntimeSource(params IJavaRuntimeSource[] sources)
    {
        _sources = sources ?? throw new ArgumentNullException(nameof(sources));
    }

    /// <param name="sources">Sources to chain, in priority order.</param>
    /// <param name="logger">Optional logger.</param>
    public CompositeJavaRuntimeSource(IEnumerable<IJavaRuntimeSource> sources, ILogger? logger = null)
    {
        var list = sources?.ToList() ?? throw new ArgumentNullException(nameof(sources));
        _sources = list.AsReadOnly();
        _logger = logger;
    }

    /// <summary>Describe the first runtime offered by the source chain.</summary>
    public async Task<JavaRuntimePlan?> DescribeAsync(
        JavaRequirement requirement,
        CancellationToken ct = default)
    {
        foreach (var source in _sources)
        {
            try
            {
                var result = await source.DescribeAsync(requirement, ct).ConfigureAwait(false);
                if (result != null)
                    return result;
            }
            catch (OperationCanceledException) { throw; }
            catch (InvalidDataException) { throw; }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex,
                    "Java runtime source {SourceType} could not describe a runtime; trying next source.",
                    source.GetType().Name);
            }
        }

        return null;
    }

    /// <summary>Try each source in order; returns the first installed runtime path.</summary>
    public async Task<string?> TryInstallAsync(
        JavaRequirement requirement,
        PathsConfig paths,
        IProgress<FileProgress>? fileProgress = null,
        IProgress<ByteProgress>? byteProgress = null,
        CancellationToken ct = default)
    {
        foreach (var source in _sources)
        {
            try
            {
                var result = await source.TryInstallAsync(
                    requirement, paths, fileProgress, byteProgress, ct)
                    .ConfigureAwait(false);

                if (result != null)
                    return result;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Java runtime source {SourceType} failed; trying next source.",
                    source.GetType().Name);
                // Source failed — try the next one
            }
        }

        return null;
    }
}
