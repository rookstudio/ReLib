using ReLib.Engine.Abstractions.Placeholders;
using ReLib.Engine.Abstractions.Process;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Abstractions.Launch;

/// <summary>The Launch module: owns the whole launch story — the Java step, placeholder
/// expansion, trait application, tier dispatch, and process start, plus pre/post shell hooks.
/// Both members run the same pipeline, so the printed command line never diverges from a
/// real launch.</summary>
public interface ILaunchExecutor
{
    /// <summary>Launch the game process. With {@code waitForExit: false} the process is
    /// started detached (inherits the console, method returns right after start).
    /// <paramref name="paths"/> and per-call <paramref name="options"/> (memory/window/server,
    /// pre/post hooks) are supplied per call — nothing is baked into the executor.</summary>
    Task<ProcessResult> LaunchAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        bool waitForExit = true,
        CancellationToken ct = default);

    /// <summary>Describe the exact process invocation without starting it: the same Java step,
    /// placeholder expansion, trait application and tier dispatch <c>LaunchAsync(profile, …)</c>
    /// performs, returned as a <see cref="ProcessLaunchConfig"/>. The caller can inspect, approve,
    /// or start exactly this config; no pre/post hooks run here.</summary>
    Task<ProcessLaunchConfig> DescribeLaunchAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        CancellationToken ct = default)
        => throw new NotSupportedException(
            "This ILaunchExecutor implementation predates exact launch description.");

    /// <summary>Start an already described invocation verbatim. This is the start half of
    /// <see cref="DescribeLaunchAsync"/>: no profile, Java discovery, placeholder or trait work is
    /// repeated, so what was approved is what starts. Pre/post hooks are the caller's concern on
    /// this path.</summary>
    Task<ProcessResult> LaunchAsync(
        ProcessLaunchConfig config,
        bool waitForExit = true,
        CancellationToken ct = default)
        => throw new NotSupportedException(
            "This ILaunchExecutor implementation predates starting a described config.");

    /// <summary>Build the command line without launching (for --print mode). Runs the same
    /// pipeline as <c>LaunchAsync(profile, …)</c> — including Java resolution, which may install
    /// a runtime — and throws the same exceptions. The returned text is a preview: implementations
    /// apply the context's censor filter, so a token appears as its replacement.</summary>
    Task<string> BuildCommandLineAsync(LaunchProfile profile, PlaceholderContext context, CancellationToken ct = default);

    /// <summary>Build the command line with the caller's paths and launch options. The default
    /// overload preserves the historical behavior of resolving Java against empty paths. The
    /// returned text is a censored preview; <see cref="DescribeLaunchAsync"/> carries the exact
    /// arguments.</summary>
    Task<string> BuildCommandLineAsync(
        LaunchProfile profile,
        PlaceholderContext context,
        PathsConfig paths,
        LaunchOptions? options = null,
        CancellationToken ct = default)
        => throw new NotSupportedException(
            "This ILaunchExecutor implementation predates path-aware command-line building.");
}
