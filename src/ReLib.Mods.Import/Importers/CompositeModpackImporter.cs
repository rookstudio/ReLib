using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import.Importers;

/// <summary>Tries registered <see cref="IModpackImporter"/> implementations.
/// Uses <see cref="ImportDetector.Detect"/> to auto-detect the format first,
/// dispatching straight to the importer that declares it, and falling back
/// to trial-and-error for unknown formats.</summary>
public sealed class CompositeModpackImporter : IModpackImporter
{
    private readonly IReadOnlyList<IModpackImporter> _importers;

    /// <summary>Map from detected format to importer index for O(1) dispatch.
    /// Built from each importer's declared <see cref="IModpackImporter.Format"/>.</summary>
    private readonly Dictionary<ImportPackFormat, IModpackImporter> _formatMap;

    /// <param name="importers">Importers to dispatch to, in declaration order.</param>
    public CompositeModpackImporter(IEnumerable<IModpackImporter> importers)
    {
        var list = importers?.ToList() ?? throw new ArgumentNullException(nameof(importers));
        _importers = list.AsReadOnly();

        _formatMap = new Dictionary<ImportPackFormat, IModpackImporter>();
        foreach (var imp in list)
        {
            if (imp.Format is { } fmt)
                _formatMap[fmt] = imp;
        }
    }

    /// <inheritdoc/>
    public ImportPackFormat? Format => null;

    /// <inheritdoc/>
    public async Task<ModpackInspection?> InspectAsync(
        string packPath, CancellationToken ct = default)
    {
        var detected = ImportDetector.Detect(packPath);
        IModpackImporter? matchedImporter = null;

        if (detected != ImportPackFormat.Unknown &&
            _formatMap.TryGetValue(detected, out matchedImporter))
        {
            var inspection = await matchedImporter.InspectAsync(packPath, ct).ConfigureAwait(false);
            if (inspection != null)
                return inspection;
        }

        foreach (var importer in _importers)
        {
            if (importer == matchedImporter)
                continue;

            var inspection = await importer.InspectAsync(packPath, ct).ConfigureAwait(false);
            if (inspection != null)
                return inspection;
        }

        return null;
    }

    /// <inheritdoc/>
    public async Task<ImportResult?> TryImportAsync(
        string packPath, string instanceDir,
        IProgress<double>? progress = null, CancellationToken ct = default)
    {
        // Auto-detect the format
        var detected = ImportDetector.Detect(packPath);

        // Direct dispatch if we know the format and have a matching importer
        IModpackImporter? matchedImporter = null;
        if (detected != ImportPackFormat.Unknown &&
            _formatMap.TryGetValue(detected, out matchedImporter))
        {
            var result = await matchedImporter.TryImportAsync(packPath, instanceDir, progress, ct)
                .ConfigureAwait(false);
            if (result != null)
                return result;
        }

        // Fallback: try all importers in order, skipping the one already tried above
        // (its declared format was detected, so re-running it can only waste work).
        foreach (var importer in _importers)
        {
            if (importer == matchedImporter)
                continue;

            var result = await importer.TryImportAsync(packPath, instanceDir, progress, ct)
                .ConfigureAwait(false);
            if (result != null)
                return result;
        }

        return null;
    }
}
