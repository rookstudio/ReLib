using System.IO.Compression;
using System.Text.Json;
using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;
using ReLib.Mods.Import.Models;

namespace ReLib.Mods.Import.Importers;

/// <summary>Detects the format of a modpack or instance pack file.
/// Examines file extension and ZIP contents to determine the format.</summary>
public static class ImportDetector
{
    /// <summary>Detects the format of a modpack file by extension then ZIP contents.
    /// Returns <see cref="ImportPackFormat.Unknown"/> if detection fails.</summary>
    public static ImportPackFormat Detect(string path)
    {
        if (!File.Exists(path))
            return ImportPackFormat.Unknown;

        var ext = Path.GetExtension(path).ToLowerInvariant();

        // .mrpack is always Modrinth
        if (ext == ".mrpack")
            return ImportPackFormat.MrPack;

        if (ext != ".zip")
            return ImportPackFormat.Unknown;

        // Inspect ZIP contents
        try
        {
            using var archive = ZipFile.OpenRead(path);

            // MultiMC / Prism: contains instance.cfg or mmc-pack.json at root
            if (archive.GetEntry("instance.cfg") != null ||
                archive.GetEntry("mmc-pack.json") != null)
                return ImportPackFormat.MultiMc;

            // CurseForge: contains manifest.json at root
            if (archive.GetEntry("manifest.json") != null)
                return ImportPackFormat.CurseForge;

            // Technic: contains bin/modpack.jar
            if (archive.GetEntry("bin/modpack.jar") != null)
                return ImportPackFormat.Technic;

            return ImportPackFormat.Unknown;
        }
        catch (InvalidDataException)
        {
            return ImportPackFormat.Unknown;
        }
    }
}
