using System.IO.Compression;
using System.Text.Json;

namespace ReLib.Mods.Metadata.Forge;

/// <summary>
/// Reads mod metadata from Forge's legacy <c>mcmod.info</c> format.
/// Used by Forge mods for Minecraft 1.0 through 1.12.2.
///
/// Two formats exist:
/// <list type="bullet">
///   <item>v1 — root is a JSON array of mod objects</item>
///   <item>v2 — root is an object with <c>"modList"</c> array (FML spec)</item>
/// </list>
/// Both contain <c>modid</c>, <c>name</c>, <c>description</c>, <c>version</c>, <c>authorList</c>.
/// </summary>
internal static class McmodInfoReader
{
    public static JarMetadata? TryRead(ZipArchive archive)
    {
        if (!JarEntryReader.TryGetEntryText(archive, "mcmod.info", out var content)
            || !JarEntryReader.TryParseJson(content, out var doc))
            return null;

        using var _ = doc;
        var root = doc.RootElement;

        JsonElement.ArrayEnumerator modEntries;

        switch (root.ValueKind)
        {
            case JsonValueKind.Array:
                modEntries = root.EnumerateArray();
                break;

            case JsonValueKind.Object:
                {
                    // FML spec uses "modList" (capital L). Accept the lowercase variant too
                    // for files written by tools that got the casing wrong.
                    if ((!root.TryGetProperty("modList", out var modlist)
                         && !root.TryGetProperty("modlist", out modlist))
                        || modlist.ValueKind != JsonValueKind.Array)
                        return null;
                    modEntries = modlist.EnumerateArray();
                    break;
                }

            default:
                return null;
        }

        foreach (var modEntry in modEntries)
        {
            var name = JarEntryReader.TryGetString(modEntry, "name");
            if (name == null)
                continue;

            var description = JarEntryReader.TryGetString(modEntry, "description");
            var version = JarEntryReader.TryGetString(modEntry, "version");

            IReadOnlyList<string>? authors = null;
            // FML schema names the field "authorList"; "authors" appears in files
            // written by some tools — accept both.
            if (modEntry.TryGetProperty("authorList", out var a)
                || modEntry.TryGetProperty("authors", out a))
            {
                if (a.ValueKind == JsonValueKind.String)
                {
                    authors = a.GetString()!
                        .Split(',')
                        .Select(s => s.Trim())
                        .Where(s => s.Length > 0)
                        .ToList()
                        .AsReadOnly();
                }
                else if (a.ValueKind == JsonValueKind.Array)
                {
                    authors = a.EnumerateArray()
                        .Select(x => x.GetString())
                        .Where(x => x != null)
                        .Select(x => x!)
                        .ToList()
                        .AsReadOnly();
                }
            }

            // Only return the first mod entry
            return new JarMetadata(name, version, description, authors);
        }

        return null;
    }
}
