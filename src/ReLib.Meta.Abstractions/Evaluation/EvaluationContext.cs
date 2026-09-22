namespace ReLib.Meta.Abstractions.Evaluation;

/// <summary>Current platform and feature context for evaluating <see cref="LaunchRule"/>s.
/// Rules control whether a library or argument is included based on the current OS,
/// architecture, and enabled features (e.g. demo mode, custom resolution).</summary>
public sealed record EvaluationContext
{
    /// <summary>OS name. Canonical values match Mojang conventions:
    /// <c>"linux"</c>, <c>"windows"</c>, <c>"osx"</c>, <c>"osx-arm64"</c>.</summary>
    public required string OsName { get; init; }

    /// <summary>OS architecture: <c>"x86"</c>, <c>"x64"</c>, <c>"arm64"</c>.</summary>
    public string? OsArch { get; init; }

    /// <summary>OS version string, matched against a rule's
    /// <see cref="Libraries.LaunchRule.OsVersion"/> regex (Mojang gates some Windows natives
    /// with <c>^10\.</c>). Null means "unknown" — a rule carrying an OS-version constraint
    /// then never matches. <see cref="Platform.OsVersion"/> supplies the current machine's value.</summary>
    public string? OsVersion { get; init; }

    /// <summary>Enabled feature flags. Evaluated against rule feature requirements.
    /// Common features: <c>is_demo_user</c>, <c>has_custom_resolution</c>,
    /// <c>is_quick_play_multiplayer</c>, etc.</summary>
    public IReadOnlySet<string> Features { get; init; } = new HashSet<string>();
}
