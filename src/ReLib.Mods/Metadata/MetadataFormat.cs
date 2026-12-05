using System.IO.Compression;

namespace ReLib.Mods.Metadata;

/// <summary>
/// One row of the metadata dispatch table: the zip entry names a format claims
/// and the parser that maps a matching entry to <see cref="JarMetadata"/>.
/// A new format = one table row; the zip core never changes.
/// </summary>
internal readonly record struct MetadataFormat(
    string Name,
    string[] EntryNames,
    Func<ZipArchive, CancellationToken, Task<JarMetadata?>> TryRead);
