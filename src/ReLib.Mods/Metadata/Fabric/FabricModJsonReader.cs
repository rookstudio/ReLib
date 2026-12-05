using System.Buffers;
using System.IO.Compression;
using System.Text.Json;

namespace ReLib.Mods.Metadata.Fabric;

/// <summary>
/// Reads mod metadata from Fabric's <c>fabric.mod.json</c> or Quilt's <c>quilt.mod.json</c>.
/// </summary>
internal static class FabricModJsonReader
{
    public static async Task<JarMetadata?> TryReadAsync(ZipArchive archive, CancellationToken ct = default)
    {
        var entry = archive.GetEntry("fabric.mod.json")
                 ?? archive.GetEntry("quilt.mod.json");
        if (entry == null)
            return null;

        try
        {
            // Some mod authors embed literal control chars in JSON string values,
            // which violates RFC 8259 and causes JsonException in System.Text.Json.
            // We only escape control chars INSIDE string values (tracked via quote state).
            // Control chars as JSON whitespace (\t, \n, \r between tokens) must be kept intact.
            // That rewrite needs the whole document as text, so the entry is read out in full
            // and released here rather than deserialized straight from the stream.
            string raw;
            var stream = await entry.OpenAsync(ct).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                using var reader = new StreamReader(stream);
                raw = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
            }

            var maxLen = raw.Length + raw.Length * 5;
            var rented = ArrayPool<char>.Shared.Rent(maxLen);
            try
            {
                var pos = 0;
                var inString = false;
                var escape = false;
                foreach (var c in raw)
                {
                    if (escape) { escape = false; rented[pos++] = c; continue; }
                    if (c == '\\') { escape = true; rented[pos++] = c; continue; }
                    if (c == '"' && !escape) { inString = !inString; rented[pos++] = c; continue; }

                    if (inString && c < 0x20)
                    {
                        rented[pos++] = '\\';
                        rented[pos++] = 'u';
                        rented[pos++] = "0123456789abcdef"[(c >> 12) & 0xF];
                        rented[pos++] = "0123456789abcdef"[(c >> 8) & 0xF];
                        rented[pos++] = "0123456789abcdef"[(c >> 4) & 0xF];
                        rented[pos++] = "0123456789abcdef"[c & 0xF];
                    }
                    else
                    {
                        rented[pos++] = c;
                    }
                }

                using var doc = JsonDocument.Parse(new string(rented, 0, pos));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    return null;

                var name = JarEntryReader.TryGetString(root, "name");
                var description = JarEntryReader.TryGetString(root, "description");
                var version = JarEntryReader.TryGetString(root, "version");

                // Fabric: authors is an array of objects with "name" field
                // Quilt: same structure
                IReadOnlyList<string>? authors = null;
                if (root.TryGetProperty("authors", out var a) && a.ValueKind == JsonValueKind.Array)
                {
                    var list = new List<string>();
                    foreach (var author in a.EnumerateArray())
                    {
                        if (author.ValueKind == JsonValueKind.String)
                            list.Add(author.GetString()!);
                        else if (author.TryGetProperty("name", out var an))
                            list.Add(an.GetString() ?? "?");
                    }
                    authors = list.AsReadOnly();
                }

                if (name != null) return new JarMetadata(name, version, description, authors);
                return null;
            }
            finally
            {
                ArrayPool<char>.Shared.Return(rented);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
