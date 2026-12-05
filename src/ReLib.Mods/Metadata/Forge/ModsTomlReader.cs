using System.IO.Compression;
using System.Text;

namespace ReLib.Mods.Metadata.Forge;

/// <summary>
/// Reads mod metadata from Forge/NeoForge's <c>META-INF/mods.toml</c> or <c>META-INF/neoforge.mods.toml</c>.
/// </summary>
internal static class ModsTomlReader
{
    private static readonly string[] TomlPaths = ["META-INF/neoforge.mods.toml", "META-INF/mods.toml"];

    public static JarMetadata? TryRead(ZipArchive archive)
    {
        foreach (var path in TomlPaths)
        {
            if (!JarEntryReader.TryGetEntryText(archive, path, out var content))
                continue;

            var result = TryReadEntry(content);
            if (result != null) return result;
        }

        return null;
    }

    private static JarMetadata? TryReadEntry(string content)
    {
        try
        {
            // Minimal TOML parser for mods.toml — only cares about [[mods]] table
            // Format: [[mods]]
            //         displayName = "..."
            //         description = "..."
            //         version = "..."
            //         authors = "..."
            string? name = null, description = null, version = null;
            IReadOnlyList<string>? authors = null;
            bool inModsTable = false;
            bool foundModsSection = false;

            // Multiline-string accumulation state (description spans several lines).
            string? multiKey = null;
            string multiDelim = "";
            var multiValue = new StringBuilder();

            void Assign(string key, string value)
            {
                switch (key)
                {
                    case "displayname": name = value; break;
                    case "description": description = value; break;
                    case "version": version = value; break;
                    case "authors" when value.Length > 0: authors = [value]; break;
                }
            }

            foreach (var rawLine in content.Split('\n'))
            {
                if (multiKey != null)
                {
                    var closeIdx = rawLine.IndexOf(multiDelim, StringComparison.Ordinal);
                    if (closeIdx < 0)
                    {
                        multiValue.Append(rawLine.TrimEnd('\r')).Append('\n');
                        continue;
                    }

                    multiValue.Append(rawLine, 0, closeIdx);
                    // Trim the newline the closing delimiter swallows (TOML folds it).
                    Assign(multiKey, multiValue.ToString().TrimEnd('\n'));
                    multiKey = null;
                    continue;
                }

                var trimmed = rawLine.Trim();
                if (trimmed.StartsWith("[[mods]]", StringComparison.Ordinal))
                {
                    if (foundModsSection) break; // Only the first [[mods]] section
                    inModsTable = true;
                    foundModsSection = true;
                    continue;
                }

                if (!inModsTable) continue;
                if (trimmed.StartsWith('[') && trimmed != "[[mods]]")
                    break; // Next section

                if (!TryParseTomlValue(trimmed, out var key, out var value, out var multiline))
                    continue;

                if (multiline != null)
                {
                    // Seed the accumulator with the content after the opening delimiter;
                    // the final value is assigned when the closing delimiter is seen.
                    multiKey = key;
                    multiDelim = multiline;
                    multiValue.Clear();
                    multiValue.Append(value ?? "");
                    // Keep the newline between same-line opener content and the following
                    // physical lines; without it 'First<LF>second' would parse as 'Firstsecond'.
                    if (!string.IsNullOrEmpty(value))
                        multiValue.Append('\n');
                    continue;
                }

                if (value != null)
                    Assign(key, value);
            }

            if (name != null) return new JarMetadata(name, version, description, authors);
            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Parse a single <c>key = value</c> line of the <c>[[mods]]</c> table.
    /// Handles basic strings, literal strings, inline comments, and multiline string
    /// openers (returns the closing delimiter in <paramref name="multiline"/> when the
    /// value spans further lines).</summary>
    private static bool TryParseTomlValue(
        string line, out string key, out string? value, out string? multiline)
    {
        key = "";
        value = null;
        multiline = null;

        var eqIdx = line.IndexOf('=', StringComparison.Ordinal);
        if (eqIdx <= 0) return false;
        // TOML keys are case-sensitive, but the fields we care about are matched
        // case-insensitively (files use displayName/displayname interchangeably).
        key = line[..eqIdx].Trim().ToLowerInvariant();
        if (key.Length == 0) return false;

        var raw = line[(eqIdx + 1)..].Trim();

        // Multiline strings: """...""" and '''...'''
        if (raw.StartsWith("\"\"\"", StringComparison.Ordinal))
        {
            var rest = raw[3..];
            var closeIdx = rest.IndexOf("\"\"\"", StringComparison.Ordinal);
            if (closeIdx >= 0)
                value = UnescapeBasic(rest[..closeIdx]);
            else
            {
                multiline = "\"\"\"";
                value = rest;
            }
            return true;
        }
        if (raw.StartsWith("'''", StringComparison.Ordinal))
        {
            var rest = raw[3..];
            var closeIdx = rest.IndexOf("'''", StringComparison.Ordinal);
            if (closeIdx >= 0)
                value = rest[..closeIdx];
            else
            {
                multiline = "'''";
                value = rest;
            }
            return true;
        }

        // Inline comment — only outside quoted strings
        raw = StripInlineComment(raw);
        if (raw.Length == 0)
        {
            value = "";
            return true;
        }

        if (raw.Length >= 2 && raw[0] == '\'' && raw[^1] == '\'')
            value = raw[1..^1]; // Literal string — no escape processing
        else if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
            value = UnescapeBasic(raw[1..^1]);
        else
            value = raw; // Bare value (number, boolean)

        return true;
    }

    private static string UnescapeBasic(string s)
        => s.Replace("\\\"", "\"", StringComparison.Ordinal)
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\t", "\t", StringComparison.Ordinal);

    private static string StripInlineComment(string raw)
    {
        var inBasic = false;
        var inLiteral = false;
        for (var i = 0; i < raw.Length; i++)
        {
            switch (raw[i])
            {
                // A backslash-escaped quote must not toggle the basic-string state, or a
                // '#' later in the value would be mistaken for a comment.
                case '"' when !inLiteral && !IsEscaped(raw, i): inBasic = !inBasic; break;
                case '\'' when !inBasic: inLiteral = !inLiteral; break;
                case '#' when !inBasic && !inLiteral:
                    return raw[..i].TrimEnd();
            }
        }
        return raw;
    }

    private static bool IsEscaped(string s, int index)
    {
        var slashes = 0;
        for (var i = index - 1; i >= 0 && s[i] == '\\'; i--)
            slashes++;
        return slashes % 2 == 1;
    }
}
