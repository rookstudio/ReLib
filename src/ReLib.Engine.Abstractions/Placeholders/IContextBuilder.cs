using ReLib.Auth.Abstractions;
using ReLib.Engine.Abstractions.Launch;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Abstractions.Placeholders;

/// <summary>Builds a fully populated PlaceholderContext from a resolved profile and
/// per-call launch options (memory/window/server). Does NOT resolve auth sessions —
/// that is the caller's responsibility.</summary>
public interface IContextBuilder
{
    /// <summary>Build a PlaceholderContext: resolve paths, extract natives if present,
    /// and reconstruct virtual assets for legacy versions. <paramref name="options"/>
    /// carries the same per-call launch knobs as the launch pipeline.</summary>
    Task<PlaceholderContext> BuildContext(
        LaunchProfile profile,
        PathsConfig paths,
        string version,
        AuthSession session,
        LaunchOptions? options,
        CancellationToken ct);
}
