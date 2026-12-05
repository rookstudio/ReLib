namespace ReLib.Mods.Abstractions.Models;

/// <summary>Origin of a mod file.</summary>
public enum ModSource
{
    /// <summary>Installed manually or from an unknown source.</summary>
    Manual = 0,
    /// <summary>Downloaded from Modrinth.</summary>
    Modrinth = 1,
    /// <summary>Downloaded from CurseForge.</summary>
    CurseForge = 2,
    /// <summary>Installed from a Modrinth .mrpack modpack file.</summary>
    MrPack = 3,
}
