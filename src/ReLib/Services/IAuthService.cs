using ReLib.Auth.Abstractions;

namespace ReLib.Services;

/// <summary>Resolves authentication sessions.</summary>
interface IAuthService
{
    /// <summary>Resolve an auth session: <c>config.Session</c> → <c>config.Authenticator</c>
    /// (silent, then interactive) → <see cref="SessionResolutionException"/>. There is no offline
    /// fallback at this layer; an implementation that invented one would hand the launcher a
    /// signed-out account while reporting success.</summary>
    Task<AuthSession> ResolveSessionAsync(AuthConfig config, CancellationToken ct);
}
