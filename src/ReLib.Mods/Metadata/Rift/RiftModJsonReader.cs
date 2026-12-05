using System.IO.Compression;
namespace ReLib.Mods.Metadata.Rift;

/// <summary>
/// Reads mod metadata from the Rift mod loader's <c>riftmod.json</c>.
/// Rift was a short-lived loader for Minecraft 1.13–1.14.
/// Format:
/// <code>
/// {
///   "id": "modid",
///   "name": "Mod Name",
///   "version": "1.0",
///   "author": "Author",
///   "description": "...",
///   "entrypoint": "com.example.ModClass"
/// }
/// </code>
/// </summary>
internal static class RiftModJsonReader
{
    public static JarMetadata? TryRead(ZipArchive archive)
        => SimpleJsonModReader.TryRead(archive, "riftmod.json");
}
