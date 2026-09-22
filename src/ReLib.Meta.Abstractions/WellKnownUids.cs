namespace ReLib.Meta.Abstractions;

/// <summary>Well-known component uids used across the meta-launcher meta-repository format.
/// This is the KNOWN set the launcher actively uses — not a registry of every component
/// in existence. Loader/game uids are external contracts (Mojang meta, loader meta), so
/// treat new ones as "discover by index", not "add here": only add a constant when the
/// launcher itself references the uid (resolution roots, loader catalog, tests).</summary>
public static class WellKnownUids
{
    /// <summary>The Minecraft game component.</summary>
    public const string Minecraft = "net.minecraft";

    /// <summary>Forge loader component.</summary>
    public const string Forge = "net.minecraftforge";

    /// <summary>NeoForge loader component (forks Forge's uid space).</summary>
    public const string NeoForge = "net.neoforged";

    /// <summary>Fabric loader component.</summary>
    public const string Fabric = "net.fabricmc.fabric-loader";

    /// <summary>Quilt loader component (fork of Fabric's loader).</summary>
    public const string Quilt = "org.quiltmc.quilt-loader";

    /// <summary>LiteLoader component. A LaunchWrapper-tier loader (--tweakClass), served by its own
    /// meta source for the versions it targets.</summary>
    public const string LiteLoader = "com.mumfrey.liteloader";
}
