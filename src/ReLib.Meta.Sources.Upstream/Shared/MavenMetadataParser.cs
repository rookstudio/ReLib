using System.Xml.Linq;

namespace ReLib.Meta.Sources.Upstream.Shared;

/// <summary>
/// Parses Maven <c>maven-metadata.xml</c> documents. Shared by the Forge and NeoForge
/// loader shapes — the only difference between the two is the artifact path, which lives
/// in the loader's <see cref="Loader.LoaderData"/>.
/// </summary>
internal static class MavenMetadataParser
{
    /// <summary>Extract the list of version strings from a Maven metadata XML document.</summary>
    public static List<string> ParseVersionsFromMetadata(string xml)
    {
        var doc = XDocument.Parse(xml);
        var root = doc.Root;

        if (root == null) return [];

        return root
            .Element("versioning")
            ?.Element("versions")
            ?.Elements("version")
            .Select(e => e.Value)
            .Where(v => !string.IsNullOrEmpty(v))
            .ToList() ?? [];
    }
}
