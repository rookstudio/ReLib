namespace ReLib.Auth.Abstractions;

/// <summary>Authentication flow mode.</summary>
public enum AuthenticateMode
{
    /// <summary>Browser-based interactive flow.</summary>
    Interactive,
    /// <summary>Try existing token only, no user interaction.</summary>
    Silent,
    /// <summary>Silent refresh using refresh token.</summary>
    Refresh,
}

/// <summary>Contract for a Minecraft authentication provider.</summary>
public interface IAuthenticator
{
    /// <summary>Get authentication session. Throws if unsuccessful.</summary>
    Task<AuthSession> AuthenticateAsync(AuthenticateMode mode = AuthenticateMode.Interactive,
        CancellationToken ct = default);

    /// <summary>Logout, clear stored tokens.</summary>
    Task LogoutAsync(CancellationToken ct = default);

    /// <summary>Check if a valid session exists without triggering auth flow.</summary>
    Task<bool> HasValidSessionAsync(CancellationToken ct = default);
}
