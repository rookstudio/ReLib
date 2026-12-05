namespace ReLib.Mods.Providers.CurseForge;

internal static class CurseForgeEndpoints
{
    // Minecraft game ID on CurseForge
    public const int MinecraftGameId = 432;

    public const string BaseUrl = "https://api.curseforge.com/v1/";

    public static string Search(string query, int limit = 20, int offset = 0, string? mcVersion = null, string? loader = null)
    {
        // The API caps pageSize at 50 and requires index + pageSize <= 10000.
        limit = Math.Clamp(limit, 1, 50);
        offset = Math.Clamp(offset, 0, 10_000 - limit);
        return $"{BaseUrl}mods/search?gameId={MinecraftGameId}&searchFilter={Uri.EscapeDataString(query)}&pageSize={limit}&index={offset}{(mcVersion != null ? $"&gameVersion={Uri.EscapeDataString(mcVersion)}" : "")}{(loader != null ? $"&modLoaderType={LoaderToType(loader)}" : "")}";
    }

    private static int LoaderToType(string loader) => loader.ToLowerInvariant() switch
    {
        "forge" => 1,
        "cauldron" => 2,
        "liteloader" => 3,
        "fabric" => 4,
        "quilt" => 5,
        "neoforge" => 6,
        "bukkit" => 7,
        "spigot" => 8,
        "sponge" => 9,
        "modloader" => 10,
        _ => 0,
    };

    public static string ModFiles(int modId, int limit = 20, int offset = 0)
    {
        limit = Math.Clamp(limit, 1, 50);
        offset = Math.Clamp(offset, 0, 10_000 - limit);
        return $"{BaseUrl}mods/{modId}/files?pageSize={limit}&index={offset}";
    }

    public static string File(int modId, int fileId) =>
        $"{BaseUrl}mods/{modId}/files/{fileId}";

    // The mod (project) object. Only it reports allowModDistribution and links.websiteUrl;
    // neither appears on any file response.
    public static string Mod(int modId) =>
        $"{BaseUrl}mods/{modId}";
}
