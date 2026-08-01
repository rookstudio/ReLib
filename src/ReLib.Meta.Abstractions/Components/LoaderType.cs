using System.ComponentModel;

namespace ReLib.Meta.Abstractions.Components;

/// <summary>Supported mod loader types for Minecraft instances.
/// Maps to meta-component UIDs in the resolution graph.</summary>
public enum LoaderType
{
    /// <summary>Vanilla Minecraft (no mod loader).</summary>
    [Description("Vanilla Minecraft (no mod loader)")]
    Vanilla = 0,

    /// <summary>Minecraft Forge — the classic mod loader.</summary>
    [Description("Minecraft Forge — the classic mod loader")]
    Forge = 1,

    /// <summary>NeoForge — the modern Forge fork.</summary>
    [Description("NeoForge — the modern Forge fork")]
    NeoForge = 2,

    /// <summary>Fabric — lightweight mod loader.</summary>
    [Description("Fabric — lightweight mod loader")]
    Fabric = 3,

    /// <summary>Quilt — Fabric-compatible mod loader.</summary>
    [Description("Quilt — Fabric-compatible mod loader")]
    Quilt = 4,
}
