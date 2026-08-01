using ReLib.Auth.Abstractions;
using ReLib.Meta.Abstractions.Profiles;

namespace ReLib.Engine.Abstractions.Placeholders;

/// <summary>Builds a fully populated PlaceholderContext from a resolved profile and config.
/// Does NOT resolve auth sessions — that is the caller's responsibility.</summary>
public interface IContextBuilder
{
    /// <summary>Build a PlaceholderContext with all paths resolved and launch options applied.</summary>
    Task<PlaceholderContext> BuildContext(
        LaunchProfile profile,
        PathsConfig paths,
        string version,
        AuthSession session,
        ContextBuilderOptions? options,
        CancellationToken ct);
}
