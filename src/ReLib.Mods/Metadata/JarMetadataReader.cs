using System.IO.Compression;
using ReLib.Mods.Metadata.Fabric;
using ReLib.Mods.Metadata.Fallback;
using ReLib.Mods.Metadata.Forge;
using LiteLoader = ReLib.Mods.Metadata.LiteLoader;
using Meddle = ReLib.Mods.Metadata.Meddle;
using ModLoader = ReLib.Mods.Metadata.ModLoader;
using Rift = ReLib.Mods.Metadata.Rift;

namespace ReLib.Mods.Metadata;

/// <summary>
/// Facade for extracting mod metadata from JAR files.
/// One zip core (open → probe → parse) drives a priority-ordered dispatch table:
/// a format claims the zip entries it knows and supplies its parser; the first
/// matching format that yields metadata wins. Adding a format = one table row.
/// </summary>
public static class JarMetadataReader
{
    /// <summary>All known metadata formats, highest priority first.</summary>
    private static readonly MetadataFormat[] Formats =
    [
        new("fabric", ["fabric.mod.json", "quilt.mod.json"], FabricModJsonReader.TryReadAsync),
        new("mods.toml", ["META-INF/neoforge.mods.toml", "META-INF/mods.toml"], Sync(ModsTomlReader.TryRead)),
        new("mcmod.info", ["mcmod.info"], Sync(McmodInfoReader.TryRead)),
        new("litemod", ["litemod.json"], Sync(LiteLoader.LiteLoaderModJsonReader.TryRead)),
        new("rift", ["riftmod.json"], Sync(Rift.RiftModJsonReader.TryRead)),
        new("meddle", ["meddlemod.json"], Sync(Meddle.MeddleModJsonReader.TryRead)),
        new("mod.info", ["mod.info"], Sync(ModLoader.ModInfoReader.TryRead)),
        new("manifest", ["META-INF/MANIFEST.MF"], Sync(ManifestMfReader.TryRead)),
    ];

    /// <summary>
    /// Reads mod metadata from a JAR file.
    /// Returns <c>null</c> if no metadata can be extracted (corrupt JAR, unsupported format, etc.).
    /// </summary>
    public static async Task<JarMetadata?> ReadAsync(string jarPath, CancellationToken ct = default)
    {
        try
        {
            using var stream = File.OpenRead(jarPath);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);

            foreach (var format in Formats)
            {
                ct.ThrowIfCancellationRequested();

                // Only formats that actually claim an entry present in this JAR get to run
                if (!format.EntryNames.Any(name => archive.GetEntry(name) != null))
                    continue;

                try
                {
                    var result = await format.TryRead(archive, ct).ConfigureAwait(false);
                    if (result != null)
                        return result;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Corrupt content in one format — try the next one
                }
            }

            return null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null; // Corrupt or unreadable JAR — skip
        }
    }

    /// <summary>Adapts a synchronous parser to the table's async shape.</summary>
    private static Func<ZipArchive, CancellationToken, Task<JarMetadata?>> Sync(
        Func<ZipArchive, JarMetadata?> parser)
        => (archive, _) => Task.FromResult(parser(archive));
}
