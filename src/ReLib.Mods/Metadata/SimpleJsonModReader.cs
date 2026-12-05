using System.IO.Compression;
using System.Text.Json;

namespace ReLib.Mods.Metadata;

/// <summary>Shared parser for the simple single-object JSON metadata formats
/// (litemod.json, riftmod.json, meddlemod.json): name + version + description + author.
/// Formats with custom field handling (Fabric, mcmod.info) keep their own readers.</summary>
internal static class SimpleJsonModReader
{
    /// <summary>Parse <paramref name="entryName"/> as a flat JSON object of mod metadata.</summary>
    /// <param name="archive">Zip archive containing the entry.</param>
    /// <param name="entryName">Entry to read (e.g. <c>litemod.json</c>).</param>
    /// <param name="preferDisplayName">Prefer <c>displayName</c> over <c>name</c>
    /// (LiteLoader format carries both).</param>
    public static JarMetadata? TryRead(
        ZipArchive archive, string entryName, bool preferDisplayName = false)
    {
        if (!JarEntryReader.TryGetEntryText(archive, entryName, out var content)
            || !JarEntryReader.TryParseJson(content, out var doc))
            return null;
        using var _ = doc;
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return null;

        var name = preferDisplayName
            ? JarEntryReader.TryGetString(root, "displayName") ?? JarEntryReader.TryGetString(root, "name")
            : JarEntryReader.TryGetString(root, "name");
        if (name == null)
            return null;

        var version = JarEntryReader.TryGetString(root, "version");
        var description = JarEntryReader.TryGetString(root, "description");

        IReadOnlyList<string>? authors = null;
        var author = JarEntryReader.TryGetString(root, "author");
        if (author != null)
            authors = [author];

        return new JarMetadata(name, version, description, authors);
    }
}
