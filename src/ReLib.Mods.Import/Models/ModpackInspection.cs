using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Import.Models;

/// <summary>A validated, side-effect-free description of a modpack.</summary>
public sealed record ModpackInspection
{
    /// <summary>Detected archive format.</summary>
    public required ImportPackFormat Format { get; init; }

    /// <summary>Pack display name.</summary>
    public required string Name { get; init; }

    /// <summary>Stable pack-provided version identifier.</summary>
    public required string VersionId { get; init; }

    /// <summary>Suggested filesystem-safe instance identifier.</summary>
    public required string InstanceId { get; init; }

    /// <summary>Minecraft and loader roots required by the pack.</summary>
    public IReadOnlyList<ModpackComponentRoot> Roots { get; init; } = [];

    /// <summary>Remote files that must all be fetched for a complete import.</summary>
    public IReadOnlyList<ModpackDownloadFile> Files { get; init; } = [];

    /// <summary>Files embedded below the archive's overrides directory.</summary>
    public IReadOnlyList<ModpackOverrideFile> Overrides { get; init; } = [];

    /// <summary>Optional pack summary.</summary>
    public string? Summary { get; init; }
}

/// <summary>A metadata component required by a modpack.</summary>
public sealed record ModpackComponentRoot
{
    /// <summary>Component uid.</summary>
    public required string Uid { get; init; }

    /// <summary>Exact component version.</summary>
    public required string Version { get; init; }
}

/// <summary>Hashes published for a modpack file.</summary>
public sealed record ModpackFileHashes
{
    /// <summary>Lowercase SHA-1, when published.</summary>
    public string? Sha1 { get; init; }

    /// <summary>Lowercase SHA-256, when published. A launcher extension: the mrpack format
    /// itself defines SHA-1 and SHA-512, but a pack exported by a launcher may carry SHA-256.</summary>
    public string? Sha256 { get; init; }

    /// <summary>Lowercase SHA-512, when published.</summary>
    public string? Sha512 { get; init; }
}

/// <summary>Whether a file applies to one side of Minecraft.</summary>
public enum ModpackSideRequirement
{
    /// <summary>The file must be installed.</summary>
    Required = 0,

    /// <summary>The file may be installed at the launcher's discretion.</summary>
    Optional = 1,

    /// <summary>The file must not be installed.</summary>
    Unsupported = 2,
}

/// <summary>Client and server applicability for a modpack file.</summary>
public sealed record ModpackFileEnvironment
{
    /// <summary>Client-side applicability.</summary>
    public ModpackSideRequirement Client { get; init; } = ModpackSideRequirement.Required;

    /// <summary>Server-side applicability.</summary>
    public ModpackSideRequirement Server { get; init; } = ModpackSideRequirement.Required;
}

/// <summary>A remote file declared by a modpack manifest.</summary>
public sealed record ModpackDownloadFile
{
    /// <summary>Validated path relative to the instance root.</summary>
    public required string Path { get; init; }

    /// <summary>Mirror URLs in manifest order.</summary>
    public required IReadOnlyList<string> Downloads { get; init; }

    /// <summary>Expected exact byte count.</summary>
    public required long Size { get; init; }

    /// <summary>Publisher-provided content hashes.</summary>
    public required ModpackFileHashes Hashes { get; init; }

    /// <summary>Client and server applicability.</summary>
    public required ModpackFileEnvironment Environment { get; init; }

    /// <summary>The provider's project id when the format names files by a provider pair (a
    /// CurseForge pack's <c>projectID</c>), so an export can name the same file again.</summary>
    public string? ProviderProjectId { get; init; }

    /// <summary>The provider's file id paired with <see cref="ProviderProjectId"/>.</summary>
    public string? ProviderVersionId { get; init; }
}

/// <summary>A file embedded in the modpack archive.</summary>
public sealed record ModpackOverrideFile
{
    /// <summary>Validated path relative to the instance root.</summary>
    public required string Path { get; init; }

    /// <summary>The exact archive entry the bytes come from, so a consumer that stages overrides
    /// through its own storage layer can read the entry this inspection described. Null only for
    /// an inspection produced by an older caller; new inspections always set it.</summary>
    public string? ArchiveEntry { get; init; }

    /// <summary>Exact uncompressed byte count.</summary>
    public required long Size { get; init; }

    /// <summary>Hashes computed while inspecting the archive.</summary>
    public required ModpackFileHashes Hashes { get; init; }
}
