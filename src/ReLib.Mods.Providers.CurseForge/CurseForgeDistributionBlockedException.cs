using ReLib.Mods.Abstractions;

namespace ReLib.Mods.Providers.CurseForge;

/// <summary>Why CurseForge will not hand a file to a third-party client.
/// <para>The values combine: a project can both carry its author's opt-out and publish no
/// download URL, which is the usual pairing.</para></summary>
[Flags]
public enum CurseForgeDistributionBlockReason
{
    /// <summary>Nothing blocks distribution.</summary>
    None = 0,

    /// <summary>The project reports <c>allowModDistribution: false</c> — its author has
    /// opted out of third-party distribution. This is a deliberate choice by the author,
    /// not a fault, and the only compliant remedy is a manual download from the mod's own
    /// page.</summary>
    AuthorOptedOut = 1,

    /// <summary>The Core API published no <c>downloadUrl</c> for the file. Withholding the
    /// URL is how the API declines to serve a file to third-party clients.</summary>
    NoDownloadUrl = 2,
}

/// <summary>CurseForge deliberately will not serve this file to third-party clients.
/// <para>This is <b>not</b> a network, lookup, or authorization failure: the request
/// succeeded and the API answered that the file may not be redistributed. Recognise it by
/// catching this type, or by testing <see cref="ModsException.ErrorCode"/> against
/// <see cref="Code"/> — never by inspecting <see cref="Exception.Message"/>.</para>
/// <para>The correct user-facing outcome is an instruction, not an error: send the user to
/// <see cref="ModWebsiteUrl"/> to download the file by hand, then import it from disk (for
/// example through <c>IModManager.InstallModFromFileAsync</c>).</para></summary>
public sealed class CurseForgeDistributionBlockedException : ModsException
{
    /// <summary>The <see cref="ModsException.ErrorCode"/> this exception always carries, so
    /// callers holding only the abstractions can branch on it without a type reference.</summary>
    public const string Code = "DISTRIBUTION_BLOCKED";

    /// <summary>Which of the API's two withholding signals were seen.</summary>
    public CurseForgeDistributionBlockReason Reason { get; }

    /// <summary>CurseForge numeric project (mod) ID that was being resolved.</summary>
    public string ProjectId { get; }

    /// <summary>Project display name, when the mod lookup returned it.</summary>
    public string? ModName { get; }

    /// <summary>The mod's own CurseForge page (<c>links.websiteUrl</c>) — where a user can
    /// legitimately download the file by hand. Null when the mod lookup did not answer.</summary>
    public string? ModWebsiteUrl { get; }

    /// <summary>CurseForge numeric file ID that was being resolved, when known.</summary>
    public string? FileId { get; }

    /// <summary>Artifact file name, when the file lookup returned it.</summary>
    public string? FileName { get; }

    /// <param name="reason">Which withholding signals were seen. Must not be
    /// <see cref="CurseForgeDistributionBlockReason.None"/>.</param>
    /// <param name="projectId">CurseForge numeric project (mod) ID.</param>
    /// <param name="modName">Project display name, when known.</param>
    /// <param name="modWebsiteUrl">The mod's CurseForge page, when known.</param>
    /// <param name="fileId">CurseForge numeric file ID, when known.</param>
    /// <param name="fileName">Artifact file name, when known.</param>
    public CurseForgeDistributionBlockedException(
        CurseForgeDistributionBlockReason reason,
        string projectId,
        string? modName = null,
        string? modWebsiteUrl = null,
        string? fileId = null,
        string? fileName = null)
        : base(Code, BuildMessage(reason, projectId, modName, modWebsiteUrl, fileName))
    {
        Reason = reason;
        ProjectId = projectId;
        ModName = modName;
        ModWebsiteUrl = modWebsiteUrl;
        FileId = fileId;
        FileName = fileName;
    }

    private static string BuildMessage(
        CurseForgeDistributionBlockReason reason,
        string projectId,
        string? modName,
        string? modWebsiteUrl,
        string? fileName)
    {
        var subject = string.IsNullOrEmpty(modName)
            ? $"CurseForge project {projectId}"
            : $"'{modName}' (CurseForge project {projectId})";

        var artifact = string.IsNullOrEmpty(fileName) ? "" : $" file '{fileName}'";

        // The author's opt-out is the more informative signal, so it leads when both are set.
        var cause = reason.HasFlag(CurseForgeDistributionBlockReason.AuthorOptedOut)
            ? "its author does not permit third-party downloads"
            : "CurseForge published no download URL for it";

        var where = string.IsNullOrEmpty(modWebsiteUrl)
            ? "the mod's CurseForge page"
            : modWebsiteUrl;

        return $"{subject}{artifact} cannot be downloaded automatically: {cause}. "
             + $"Open {where}, download the file by hand, and import it from disk.";
    }
}
