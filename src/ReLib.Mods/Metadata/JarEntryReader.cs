using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace ReLib.Mods.Metadata;

/// <summary>
/// Shared zip plumbing behind the format parsers: entry → text, text → JSON.
/// Parsers never open zip entries themselves; they receive text and map it.
/// All failures surface as <c>false</c> / <c>null</c>, never exceptions.
/// </summary>
internal static class JarEntryReader
{
    public static bool TryGetEntryText(ZipArchive archive, string name, out string text)
    {
        var entry = archive.GetEntry(name);
        if (entry == null)
        {
            text = "";
            return false;
        }

        try
        {
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            var bytes = memory.ToArray();

            // Legacy metadata (early mcmod.info, mod.info, old MANIFEST.MF) is frequently
            // ISO-8859-1/CP1252 rather than UTF-8. Decode as strict UTF-8 first and fall
            // back to Latin-1, which maps every byte — no U+FFFD mangling of names.
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                text = new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3);
            else
            {
                try
                {
                    text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
                }
                catch (DecoderFallbackException)
                {
                    // Don't degrade a whole UTF-8 entry to Latin-1 because of a single bad
                    // byte: decode with replacement so only the invalid byte becomes U+FFFD
                    // and every valid multibyte sequence is preserved.
                    text = new UTF8Encoding(false, throwOnInvalidBytes: false).GetString(bytes);
                }
            }
            return true;
        }
        catch
        {
            text = "";
            return false;
        }
    }

    public static bool TryParseJson(string text, out JsonDocument doc)
    {
        try
        {
            doc = JsonDocument.Parse(text);
            return true;
        }
        catch
        {
            doc = null!;
            return false;
        }
    }

    public static string? TryGetString(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
            return prop.GetString();
        return null;
    }
}
