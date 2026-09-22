using ReLib.Auth.Abstractions;

namespace ReLib.Services;

/// <summary>Resolves auth sessions from configuration: pre-configured session or authenticator.
/// No implicit fallback — offline play requires explicit registration of an authenticator.</summary>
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

        // Try authenticator if no session
        if (session == null && config.Authenticator != null)
        {
            // Try silent first (reuse existing token)
            try
            {
                session = await config.Authenticator.AuthenticateAsync(
                    AuthenticateMode.Silent, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Silent failed — try interactive below
                failures = [ex];
            }

            if (session == null || !session.IsValid)
            {
                try
                {
                    session = await config.Authenticator.AuthenticateAsync(
                        AuthenticateMode.Interactive, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Interactive also failed — no session available
                    (failures ??= []).Add(ex);
                }
            }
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
