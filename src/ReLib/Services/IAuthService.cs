using ReLib.Auth.Abstractions;

namespace ReLib.Services;

/// <summary>Resolves authentication sessions.</summary>
interface IAuthService
{
    /// <summary>Resolve an auth session: config.Session -> config.Authenticator -> offline fallback.</summary>
    Task<AuthSession> ResolveSessionAsync(AuthConfig config, CancellationToken ct);
}
