using System.IO.Compression;
namespace ReLib.Mods.Metadata.LiteLoader;

/// <summary>
/// Reads mod metadata from LiteLoader's <c>litemod.json</c> inside a
/// <c>.litemod</c> archive (also valid as <c>.jar</c>).
///
/// Format example:
/// <code>
/// {
///   "name": "tweakeroo",
///   "displayName": "Tweakeroo",
///   "version": "0.31.0",
///   "author": "masa",
///   "mcversion": "1.12.2",
///   "description": "..."
/// }
/// </code>
///
/// Used by LiteLoader mods (Minecraft 1.5–1.12 era), most notably
/// the masa suite: MaLiLib, Litematica, Tweakeroo, MiniHUD.
/// </summary>
internal static class LiteLoaderModJsonReader
{
    public static JarMetadata? TryRead(ZipArchive archive)
        // Prefer displayName over name (displayName is the human-readable title)
        => SimpleJsonModReader.TryRead(archive, "litemod.json", preferDisplayName: true);
}
