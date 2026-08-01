namespace ReLib.Meta.Abstractions.Components;

/// <summary>Category of a metadata component.</summary>
public enum ComponentKind
{
    /// <summary>Game client itself (net.minecraft).</summary>
    Game,
    /// <summary>Mod loader (forge, fabric, quilt, liteloader).</summary>
    Loader,
    /// <summary>Java runtime (com.azul.java, net.adoptium.java, net.minecraft.java).</summary>
    JavaRuntime,
    /// <summary>Assets/resources index (separate from game component).</summary>
    Assets,
    /// <summary>Generic patch/mod (future extension).</summary>
    Patch,
}
