using System.IO.Compression;
namespace ReLib.Mods.Metadata.Meddle;

/// <summary>
/// Reads mod metadata from the Meddle mod loader's <c>meddlemod.json</c>.
/// Meddle was a Fabric predecessor for Minecraft 1.9–1.12 snapshots.
/// Format:
/// <code>
/// {
///   "id": "modid",
///   "name": "Mod Name",
///   "version": "1.0",
///   "author": "Author",
///   "description": "...",
///   "mixins": ["mixins.modid.json"]
/// }
/// </code>
/// </summary>
internal static class MeddleModJsonReader
{
    public static JarMetadata? TryRead(ZipArchive archive)
        => SimpleJsonModReader.TryRead(archive, "meddlemod.json");
}
