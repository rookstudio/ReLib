namespace ReLib.Engine.Placeholders;

/// <summary>Decides which session values are auto-censored. A censor filter replaces every
/// occurrence of its key in captured output and previews, so a sentinel such as the offline
/// token <c>"0"</c> or <c>"offline"</c> would corrupt every path and version containing that
/// text. Real bearer tokens are far longer; the floor keeps sentinels out while still catching
/// every credential a provider issues.</summary>
internal static class CensorPolicy
{
    /// <summary>Shortest automatically censored value. Callers can still censor a shorter value
    /// explicitly through <see cref="ReLib.Engine.Abstractions.Process.ProcessLaunchConfig.CensorFilter"/>.</summary>
    internal const int MinimumSecretLength = 8;

    /// <summary>True when <paramref name="value"/> is long enough to be a credential rather than
    /// a sentinel.</summary>
    internal static bool IsCredential(string? value) =>
        value is { Length: >= MinimumSecretLength };
}
