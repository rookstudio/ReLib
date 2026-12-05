using ReLib.Mods.Abstractions;

namespace ReLib.Mods.Import;

/// <summary>Why a CurseForge pack file requires manual resolution.</summary>
public enum CurseForgeImportBlockReason
{
    /// <summary>No CurseForge API key was configured, so official file metadata cannot be read.</summary>
    ApiKeyRequired,

    /// <summary>The CurseForge API withheld the file's official download URL.</summary>
    NoDownloadUrl,
}

/// <summary>A CurseForge pack file cannot be downloaded automatically through the official API.
/// Catch this exception or compare <see cref="ModsException.ErrorCode"/> with <see cref="Code"/>
/// to present a manual-download workflow.</summary>
public sealed class CurseForgeImportBlockedException : ModsException
{
    /// <summary>Stable diagnostic code for manual CurseForge resolution.</summary>
    public const string Code = "CURSEFORGE_MANUAL_DOWNLOAD_REQUIRED";

    /// <summary>Why automatic import is unavailable.</summary>
    public CurseForgeImportBlockReason Reason { get; }

    /// <summary>Path to the pack being imported.</summary>
    public string PackPath { get; }

    /// <summary>CurseForge project ID from the pack manifest.</summary>
    public int ProjectId { get; }

    /// <summary>CurseForge file ID from the pack manifest.</summary>
    public int FileId { get; }

    /// <summary>Artifact file name, when returned by the API.</summary>
    public string? FileName { get; }

    /// <param name="packPath">Path to the pack being imported.</param>
    /// <param name="projectId">CurseForge project ID.</param>
    /// <param name="fileId">CurseForge file ID.</param>
    /// <param name="reason">Why automatic import is unavailable.</param>
    /// <param name="fileName">Artifact file name, when known.</param>
    public CurseForgeImportBlockedException(
        string packPath,
        int projectId,
        int fileId,
        CurseForgeImportBlockReason reason,
        string? fileName = null)
        : base(Code, BuildMessage(projectId, fileId, reason, fileName))
    {
        PackPath = packPath;
        ProjectId = projectId;
        FileId = fileId;
        Reason = reason;
        FileName = fileName;
    }

    private static string BuildMessage(
        int projectId, int fileId, CurseForgeImportBlockReason reason, string? fileName)
    {
        var artifact = string.IsNullOrWhiteSpace(fileName)
            ? $"file {fileId} of project {projectId}"
            : $"'{fileName}' (file {fileId} of project {projectId})";
        var cause = reason == CurseForgeImportBlockReason.ApiKeyRequired
            ? "a CurseForge API key is required to resolve its official download URL"
            : "CurseForge published no download URL, usually because the author disabled third-party distribution";
        return $"CurseForge {artifact} requires manual download: {cause}. Do not construct a CDN URL.";
    }
}
