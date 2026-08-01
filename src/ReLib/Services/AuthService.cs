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

        // Try authenticator if no session
        if (session == null && config.Authenticator != null)
        {
            // Try silent first (reuse existing token)
            try
            {
                session = await config.Authenticator.AuthenticateAsync(
                    AuthenticateMode.Silent, ct).ConfigureAwait(false);
            }
            catch
            {
                // Silent failed — try interactive below
            }

            if (session == null || !session.IsValid)
            {
                try
                {
                    session = await config.Authenticator.AuthenticateAsync(
                        AuthenticateMode.Interactive, ct).ConfigureAwait(false);
                }
                catch
                {
                    // Interactive also failed — no session available
                }
            }
        }

        // No implicit offline fallback: offline play requires an explicitly registered
        // authenticator (e.g. ReLib.Auth.Offline.OfflineAuthenticator).
        if (session is null || !session.IsValid)
        {
            throw new SessionResolutionException(
                "No auth session resolved. Set AuthConfig.Session, configure AuthConfig.Authenticator, " +
                "or register an authenticator explicitly (e.g. ReLib.Auth.Offline.OfflineAuthenticator for offline play).");
        }

        return session;
    }
}
