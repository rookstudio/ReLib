using System.IO.Compression;

namespace ReLib.Mods.Metadata.Fallback;

/// <summary>
/// Falls back to reading <c>META-INF/MANIFEST.MF</c> when no loader-specific
/// metadata file is found.
///
/// Priority order for name:
/// <list type="number">
///   <item><c>NilModName</c> (NilLoader)</item>
///   <item><c>Specification-Title</c> (Java JAR spec)</item>
///   <item><c>Implementation-Title</c> (Java JAR spec, filters garbage like "jar", "modShadeJar")</item>
/// </list>
/// </summary>
internal static class ManifestMfReader
{
    // Common garbage values for Implementation-Title in shaded/uber JARs.
    private static readonly HashSet<string> IgnoredImplementationTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "jar", "modShadeJar", "modshadejar", "shaded", "bundle",
    };

    public static JarMetadata? TryRead(ZipArchive archive)
    {
        if (!JarEntryReader.TryGetEntryText(archive, "META-INF/MANIFEST.MF", out var content))
            return null;

        string? nilModName = null;
        string? specificationTitle = null;
        string? implementationTitle = null;
        string? implementationVersion = null;
        string? nilModVersion = null;

        string? line;
        using (var reader = new StringReader(content))
        {
            while ((line = reader.ReadLine()) != null)
            {
                if (line.StartsWith("NilModName:", StringComparison.Ordinal))
                    nilModName = line["NilModName:".Length..].Trim();
                else if (line.StartsWith("NilModVersion:", StringComparison.Ordinal))
                    nilModVersion = line["NilModVersion:".Length..].Trim();
                else if (line.StartsWith("Specification-Title:", StringComparison.Ordinal))
                    specificationTitle = line["Specification-Title:".Length..].Trim();
                else if (line.StartsWith("Implementation-Title:", StringComparison.Ordinal))
                    implementationTitle = line["Implementation-Title:".Length..].Trim();
                else if (line.StartsWith("Implementation-Version:", StringComparison.Ordinal))
                    implementationVersion = line["Implementation-Version:".Length..].Trim();
            }
        }

        // NilLoader metadata takes priority
        var name = nilModName
                ?? specificationTitle
                ?? (implementationTitle != null && !IgnoredImplementationTitles.Contains(implementationTitle)
                    ? implementationTitle
                    : null);

        var version = nilModVersion ?? implementationVersion;

        return name != null ? new JarMetadata(name, version, null, null) : null;
    }
}
