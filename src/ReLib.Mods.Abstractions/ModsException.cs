using ReLib.Mods.Abstractions.Models;

namespace ReLib.Mods.Abstractions;

/// <summary>Base exception for all ReLib.Mods errors.</summary>
public abstract class ModsException : Exception
{
    /// <summary>Human-readable error code for diagnostics.</summary>
    public string ErrorCode { get; }

    /// <param name="errorCode">Stable error code (e.g. "MOD_NOT_FOUND").</param>
    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    protected ModsException(string errorCode, string message, Exception? inner = null)
        : base(message, inner)
    {
        ErrorCode = errorCode;
    }
}

/// <summary>A mod was not found on the provider or in the instance.</summary>
public sealed class ModNotFoundException : ModsException
{
    /// <summary>The mod identifier that was not found.</summary>
    public string ModId { get; }

    /// <param name="modId">The mod identifier that was not found.</param>
    /// <param name="message">Optional override message; a default is used when null.</param>
    public ModNotFoundException(string modId, string? message = null)
        : base("MOD_NOT_FOUND", message ?? $"Mod '{modId}' not found.")
    {
        ModId = modId;
    }
}

/// <summary>Download of a mod file failed (network, 4xx, 5xx).</summary>
public sealed class ModDownloadException : ModsException
{
    /// <summary>HTTP status code, if applicable.</summary>
    public int? HttpStatusCode { get; }

    /// <summary>Source URL that failed.</summary>
    public string? Url { get; }

    /// <param name="message">Error message.</param>
    /// <param name="httpStatus">HTTP status code, if applicable.</param>
    /// <param name="url">Source URL that failed.</param>
    /// <param name="inner">Inner exception, if any.</param>
    public ModDownloadException(string message, int? httpStatus = null, string? url = null, Exception? inner = null)
        : base("DOWNLOAD_FAILED", message, inner)
    {
        HttpStatusCode = httpStatus;
        Url = url;
    }
}

/// <summary>The mod provider is unavailable (network error, rate limit, timeout).</summary>
public sealed class ModProviderException : ModsException
{
    /// <summary>The provider source that failed (Modrinth, CurseForge).</summary>
    public ModSource ProviderSource { get; }

    /// <summary>HTTP status code of the failed response, if one was returned.</summary>
    public int? HttpStatusCode { get; }

    /// <param name="providerSource">The provider source that failed.</param>
    /// <param name="message">Error message.</param>
    /// <param name="httpStatus">HTTP status code of the failed response, if any.</param>
    /// <param name="inner">Inner exception, if any.</param>
    public ModProviderException(ModSource providerSource, string message, int? httpStatus = null, Exception? inner = null)
        : base("PROVIDER_ERROR", $"[{providerSource}] {message}", inner)
    {
        ProviderSource = providerSource;
        HttpStatusCode = httpStatus;
    }
}

/// <summary>Modpack import failed.</summary>
public sealed class ModpackImportException : ModsException
{
    /// <summary>Path to the pack file that failed.</summary>
    public string PackPath { get; }

    /// <param name="packPath">Path to the pack file that failed.</param>
    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    public ModpackImportException(string packPath, string message, Exception? inner = null)
        : base("IMPORT_FAILED", $"Failed to import '{packPath}': {message}", inner)
    {
        PackPath = packPath;
    }
}

/// <summary>The mod manifest file is corrupted or unreadable.</summary>
public sealed class ManifestCorruptedException : ModsException
{
    /// <summary>Path to the manifest file.</summary>
    public string ManifestPath { get; }

    /// <param name="manifestPath">Path to the manifest file.</param>
    /// <param name="message">Error message.</param>
    /// <param name="inner">Inner exception, if any.</param>
    public ManifestCorruptedException(string manifestPath, string message, Exception? inner = null)
        : base("MANIFEST_CORRUPTED", $"Manifest at '{manifestPath}' is corrupted: {message}", inner)
    {
        ManifestPath = manifestPath;
    }
}
