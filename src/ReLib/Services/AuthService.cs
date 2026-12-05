using ReLib.Auth.Abstractions;

namespace ReLib.Services;

/// <summary>Resolves auth sessions from configuration: pre-configured session or authenticator.
/// The authenticator is tried silent → refresh → interactive. No implicit offline fallback —
/// offline play requires explicit registration of an authenticator.</summary>
sealed class AuthService : IAuthService
{
    public async Task<AuthSession> ResolveSessionAsync(AuthConfig config, CancellationToken ct)
    {
        // Pre-existing session takes priority
        AuthSession? session = config.Session;

        // Every authenticator failure is kept so that the exception we throw at the end can name
        // the actual cause. A launcher that only sees "no session resolved" cannot tell a wrong
        // password from an unreachable auth server from a revoked refresh token.
        List<Exception>? failures = null;

        // Try authenticator if no session. Silent reuses a cached access token; Refresh renews
        // an expired one without prompting; Interactive is the last resort. Cancellation from any
        // attempt propagates immediately and never starts the next mode.
        var authenticator = config.Authenticator;
        if (session == null && authenticator != null)
        {
            async Task<AuthSession?> AttemptAsync(AuthenticateMode mode)
            {
                try
                {
                    var candidate = await authenticator.AuthenticateAsync(mode, ct)
                        .ConfigureAwait(false);
                    return candidate is { IsValid: true } ? candidate : null;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    (failures ??= []).Add(ex);
                    return null;
                }
            }

            session = await AttemptAsync(AuthenticateMode.Silent).ConfigureAwait(false);
            session ??= await AttemptAsync(AuthenticateMode.Refresh).ConfigureAwait(false);
            session ??= await AttemptAsync(AuthenticateMode.Interactive).ConfigureAwait(false);
        }

        // No implicit offline fallback: offline play requires an explicitly registered
        // authenticator (e.g. ReLib.Auth.Offline.OfflineAuthenticator).
        if (session is null || !session.IsValid)
        {
            const string message =
                "No auth session resolved. Set AuthConfig.Session, configure AuthConfig.Authenticator, " +
                "or register an authenticator explicitly (e.g. ReLib.Auth.Offline.OfflineAuthenticator for offline play).";

            throw failures switch
            {
                null => new SessionResolutionException(message),
                [var only] => new SessionResolutionException(message, only),
                _ => new SessionResolutionException(
                    message, new AggregateException("Every authentication attempt failed.", failures)),
            };
        }

        return session;
    }
}
