using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Importers;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import;

/// <summary>Reads a modpack or launcher instance archive into a pure
/// <see cref="ModpackInspection"/>: no writes, no downloads, and no HTTP client to own. This is the
/// entry point a launcher with its own governed storage layer uses; <see cref="MrPackImporter"/> and
/// <see cref="MultiMcImporter"/> remain for the legacy import path that applies files itself.</summary>
public static class ModpackInspector
{
    /// <summary>Detects the archive format by its marker file and inspects it. Returns null for a
    /// format this package cannot inspect without a network resolver (CurseForge, Technic).</summary>
    /// <param name="packPath">The archive to inspect.</param>
    /// <param name="ct">Cancels the inspection.</param>
    public static Task<ModpackInspection?> InspectAsync(
        string packPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packPath);
        return InspectAsync(packPath, ImportDetector.Detect(packPath), ct);
    }

    /// <summary>Inspects an archive as a known format, skipping detection. Returns null when the
    /// format is not one this package inspects purely.</summary>
    /// <param name="packPath">The archive to inspect.</param>
    /// <param name="format">The format the caller already identified.</param>
    /// <param name="ct">Cancels the inspection.</param>
    public static Task<ModpackInspection?> InspectAsync(
        string packPath, ImportPackFormat format, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packPath);
        return format switch
        {
            ImportPackFormat.MrPack => MrPackImporter.InspectFileAsync(packPath, ct),
            ImportPackFormat.MultiMc => MultiMcImporter.InspectFileAsync(packPath, ct),
            _ => Task.FromResult<ModpackInspection?>(null),
        };
    }
}
