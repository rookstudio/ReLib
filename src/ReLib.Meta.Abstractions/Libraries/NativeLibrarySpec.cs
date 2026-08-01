namespace ReLib.Meta.Abstractions.Libraries;

/// <summary>Native library per-OS classifier mapping.</summary>
public sealed record NativeLibrarySpec
{
    /// <summary>OS → classifier mapping, e.g. {"linux": "natives-linux", "windows": "natives-windows-${arch}"}</summary>
    public required IReadOnlyDictionary<string, string> Natives { get; init; }
}
