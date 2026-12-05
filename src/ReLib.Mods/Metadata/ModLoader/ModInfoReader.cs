using System.IO.Compression;

namespace ReLib.Mods.Metadata.ModLoader;

/// <summary>
/// Reads mod metadata from Risugami's ModLoader <c>mod.info</c> format.
/// Used by the original ModLoader (Beta 1.0 → Minecraft 1.6).
/// </summary>
/// <remarks>
/// Format: simple KEY=VALUE lines:
/// <code>
/// name=Example Mod
/// version=1.0
/// author=Author
/// description=A description
/// </code>
/// </remarks>
internal static class ModInfoReader
{
    public static JarMetadata? TryRead(ZipArchive archive)
    {
        if (!JarEntryReader.TryGetEntryText(archive, "mod.info", out var content))
            return null;

        string? name = null, version = null, description = null;
        string? author = null;

        string? line;
        using (var reader = new StringReader(content))
        {
            while ((line = reader.ReadLine()) != null)
            {
                var eqIdx = line.IndexOf('=', StringComparison.Ordinal);
                if (eqIdx < 0) continue;

                var key = line[..eqIdx].Trim().ToLowerInvariant();
                var value = line[(eqIdx + 1)..].Trim();

                switch (key)
                {
                    case "name":
                        name = value;
                        break;
                    case "version":
                        version = value;
                        break;
                    case "description":
                        description = value;
                        break;
                    case "author":
                        author = value;
                        break;
                }
            }
        }

        if (name == null) return null;
        IReadOnlyList<string>? authors = author != null ? [author] : null;
        return new JarMetadata(name, version, description, authors);
    }
}
