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

    /// <summary>Build the command line without launching (for --print mode). Runs the same
    /// pipeline as <see cref="LaunchAsync"/> — including Java resolution, which may install
    /// a runtime — and throws the same exceptions.</summary>
    Task<string> BuildCommandLineAsync(LaunchProfile profile, PlaceholderContext context, CancellationToken ct = default);
}
