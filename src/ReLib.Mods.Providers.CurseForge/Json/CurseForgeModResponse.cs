using System.Text.Json.Serialization;

namespace ReLib.Mods.Providers.CurseForge.Json;

internal sealed record CurseForgeModResponse
{
    [JsonPropertyName("data")]
    public required CurseForgeModData Data { get; init; }
}
