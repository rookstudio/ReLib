using ReLib.Mods.Abstractions;
using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Import.Models;

/// <summary>Result of a modpack import operation.</summary>
public sealed record ImportResult
{
    /// <summary>Suggested instance ID.</summary>
    public required string InstanceId { get; init; }

    /// <summary>Display name for the instance.</summary>
    public required string Name { get; init; }

    /// <summary>Minecraft version.</summary>
    public string? McVersion { get; init; }
    /// <summary>Mod loader type (fabric, forge, quilt, neoforge, etc.).</summary>
    public string? Loader { get; init; }

    /// <summary>Mod loader version.</summary>
    public string? LoaderVersion { get; init; }

    /// <summary>Mods included in the pack.</summary>
    public IReadOnlyList<Mod> Mods { get; init; } = [];

    /// <summary>Additional files to copy (overrides, configs, etc.).</summary>
    public IReadOnlyList<string> OverrideFiles { get; init; } = [];

    /// <summary>Human-readable summary.</summary>
    public string? Summary { get; init; }
}
