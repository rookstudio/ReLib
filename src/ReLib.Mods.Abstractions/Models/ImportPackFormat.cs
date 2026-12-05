namespace ReLib.Mods.Abstractions.Models;

/// <summary>Modpack/instance pack format for import.</summary>
public enum ImportPackFormat
{
    /// <summary>Unknown format — caller should specify explicitly.</summary>
    Unknown = 0,
    /// <summary>Modrinth .mrpack format.</summary>
    MrPack,
    /// <summary>MultiMC / Prism Launcher instance pack (.zip).</summary>
    MultiMc,
    /// <summary>CurseForge modpack (.zip).</summary>
    CurseForge,
    /// <summary>Technic launcher modpack (.zip).</summary>
    Technic,
}
