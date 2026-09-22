namespace ReLib.Meta.Abstractions.Libraries;

/// <summary>The Maven repositories the Minecraft ecosystem publishes to. Shared by the engine and
/// by every metadata source so that "the default repository" means one thing across the library.</summary>
public static class MavenRepositories
{
    /// <summary>Mojang's own library repository — the default base for a Maven coordinate that
    /// arrives without one. Hosts the classifier-specific native JARs too
    /// (<c>lwjgl-platform-*-natives-linux.jar</c> and friends).</summary>
    public const string LibrariesMinecraftNet = "https://libraries.minecraft.net/";

    /// <summary>Forge's repository — many older Forge dependencies exist only here.</summary>
    public const string MavenForgeNet = "https://maven.minecraftforge.net/";
}
