using System.IO.Compression;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import.Importers;

/// <summary>Imports a Technic launcher modpack (.zip) by extracting its game content
/// into an instance directory. Technic packs bundle mods, config, and resources
/// directly, so no mod source tracking is needed.
/// Returns <see cref="ImportResult"/> without persisting anything.</summary>
public sealed class TechnicImporter : IModpackImporter
{
    private readonly PackExtractionCore _core;

    // Directories at the root of a Technic pack containing game content.
    private static readonly string[] KnownContentDirs =
        ["mods", "config", "resourcepacks", "shaderpacks", "resources"];

    /// <inheritdoc/>
    public ImportPackFormat? Format => ImportPackFormat.Technic;

    /// <summary>Create a Technic importer.</summary>
    /// <param name="http">Optional HttpClient; only needed when file downloads are added.</param>
    public TechnicImporter(HttpClient? http = null)
    {
        _core = new PackExtractionCore(http ?? new HttpClient());
    }

    /// <inheritdoc/>
    public Task<ImportResult?> TryImportAsync(
        string packPath,
        string instanceDir,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(packPath))
            return Task.FromResult<ImportResult?>(null);

        if (string.IsNullOrWhiteSpace(instanceDir))
            throw new ArgumentException("Instance directory is required.", nameof(instanceDir));

        // Derive instance identity from the zip filename
        var name = Path.GetFileNameWithoutExtension(packPath);
        var instanceId = PackExtractionCore.Slugify(name);

        // Extract known content directories from the ZIP into instanceDir,
        // applying ZipSlip protection (skipping offending entries with a warning).
        var warnings = new List<string>();
        var overrideFiles = _core.ExtractRootDirectories(packPath, instanceDir, KnownContentDirs, warnings, ct: ct);

        var result = new ImportResult
        {
            InstanceId = instanceId,
            Name = name,
            McVersion = null,
            Loader = null,
            LoaderVersion = null,
            Mods = [],
            OverrideFiles = overrideFiles.AsReadOnly(),
            Summary = warnings.Count > 0
                ? "Imported Technic pack with warnings: " + string.Join("; ", warnings)
                : "Imported Technic pack (no mod metadata available)",
        };

        return Task.FromResult<ImportResult?>(result);
    }
}
