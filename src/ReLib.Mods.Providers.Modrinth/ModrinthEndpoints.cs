namespace ReLib.Mods.Providers.Modrinth;

internal static class ModrinthEndpoints
{
    public const string BaseUrl = "https://api.modrinth.com/v2/";

    public static string Search(string query, int limit = 20, int offset = 0, string? mcVersion = null, string? loader = null)
    {
        // Modrinth facets: strings inside one inner array are OR'd, inner arrays are AND'd.
        // Each filter must therefore be its own inner array, and values must NOT be
        // pre-escaped — JsonSerializer escapes JSON-special characters and the whole
        // serialized JSON is URL-encoded once below.
        var facets = new List<string[]>();
        if (mcVersion != null)
            facets.Add(["versions:" + mcVersion]);
        if (loader != null)
            facets.Add(["categories:" + loader]);
        var facetsParam = facets.Count > 0
            ? $"&facets={Uri.EscapeDataString(System.Text.Json.JsonSerializer.Serialize(facets))}"
            : "";
        return $"{BaseUrl}search?query={Uri.EscapeDataString(query)}&limit={limit}&offset={offset}{facetsParam}";
    }

    public static string Project(string projectId) =>
        $"{BaseUrl}project/{Uri.EscapeDataString(projectId)}";

    public static string ProjectVersions(string projectId) =>
        $"{BaseUrl}project/{Uri.EscapeDataString(projectId)}/version";

    public static string Version(string versionId) =>
        $"{BaseUrl}version/{Uri.EscapeDataString(versionId)}";

    public static string VersionFile(string hash, string algorithm = "sha1") =>
        $"{BaseUrl}version_file/{hash}?algorithm={algorithm}";
}
