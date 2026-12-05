using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import.Importers;

/// <summary>Contract for importing a modpack from a file into a launcher instance.</summary>
public interface IModpackImporter
{
    /// <summary>The pack format this importer handles, when detection can identify it;
    /// <c>null</c> for importers that cannot be dispatched by format.</summary>
    ImportPackFormat? Format { get; }

    /// <summary>Inspect the pack without downloading files or writing to an instance directory.
    /// Returns null if this importer cannot handle the format. The default preserves source
    /// compatibility for legacy importers that have not implemented pure inspection.</summary>
    Task<ModpackInspection?> InspectAsync(
        string packPath,
        CancellationToken ct = default) => Task.FromResult<ModpackInspection?>(null);

    /// <summary>Try to import the given pack file. Returns null if this importer cannot handle the format.</summary>
    Task<ImportResult?> TryImportAsync(
        string packPath,
        string instanceDir,
        IProgress<double>? progress = null,
        CancellationToken ct = default);
}
