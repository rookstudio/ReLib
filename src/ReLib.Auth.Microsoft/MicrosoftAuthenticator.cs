using ReLib.Auth.Microsoft.DeviceCodeFlow;
using ReLib.Auth.Microsoft.XboxLive;

namespace ReLib.Auth.Microsoft;

/// <summary>Microsoft authentication via OAuth device code flow + Xbox Live chain.</summary>
public sealed class MicrosoftAuthenticator : IAuthenticator
{
    private readonly DeviceCodeFlowClient _deviceCodeClient;
    private readonly XboxLiveTokenExchanger _tokenExchanger;
    private readonly string _clientId;
    private AuthSession? _cachedSession;

    /// <param name="http">HttpClient used for all Microsoft/Xbox/Minecraft service calls.</param>
    /// <param name="clientId">Azure AD application (client) id.</param>
    /// <param name="callback">Optional callback to present the device-code URL to the user.</param>
    public MicrosoftAuthenticator(
        HttpClient http,
        string clientId,
        DeviceCodeCallback? callback = null)
    {
        _clientId = clientId ?? throw new ArgumentNullException(nameof(clientId));
        _deviceCodeClient = new DeviceCodeFlowClient(http, callback);
        _tokenExchanger = new XboxLiveTokenExchanger(http);
    }

    /// <summary>Callback invoked for user to visit URL and enter code.
    /// Set before AuthenticateAsync if not provided in constructor.</summary>
    public DeviceCodeCallback? Callback
    {
        set => _deviceCodeClient.Callback = value;
    }

    /// <summary>Restore a previously persisted Microsoft session into the in-memory cache.
    /// The caller remains responsible for protecting the session's tokens at rest.</summary>
    /// <param name="session">Previously authenticated Microsoft session.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="ArgumentException">The session is not a complete Microsoft session.</exception>
    public Task RestoreSessionAsync(AuthSession session, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(session);

        if (!string.Equals(session.UserType, "msa", StringComparison.Ordinal))
            throw new ArgumentException("The restored session must have user type 'msa'.", nameof(session));
        if (string.IsNullOrWhiteSpace(session.Uuid))
            throw new ArgumentException("The restored session must have a player UUID.", nameof(session));
        if (string.IsNullOrWhiteSpace(session.Username))
            throw new ArgumentException("The restored session must have a player username.", nameof(session));
        if (string.IsNullOrWhiteSpace(session.AccessToken))
            throw new ArgumentException("The restored session must have an access token.", nameof(session));

        _cachedSession = session;
        return Task.CompletedTask;
    }

    /// <summary>Authenticate according to the requested mode. Silent mode only returns a valid
    /// cached session; refresh mode uses its saved refresh token without invoking the callback;
    /// interactive mode runs device code → Xbox → XSTS → Minecraft.</summary>
    public async Task<AuthSession> AuthenticateAsync(
        AuthenticateMode mode = AuthenticateMode.Interactive,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        TokenResponse tokenResponse;
        switch (mode)
        {
            case AuthenticateMode.Silent:
                if (_cachedSession?.IsValid == true)
                    return _cachedSession;
                throw new AuthSessionUnavailableException(
                    "No valid cached Microsoft session is available for silent authentication.");

            case AuthenticateMode.Refresh:
                if (string.IsNullOrWhiteSpace(_cachedSession?.RefreshToken))
                {
                    throw new AuthRefreshUnavailableException(
                        "The cached Microsoft session has no refresh token.");
                }
                tokenResponse = await _deviceCodeClient.RefreshTokenAsync(
                    _clientId, _cachedSession.RefreshToken, ct).ConfigureAwait(false);
                break;

            case AuthenticateMode.Interactive:
                var deviceCode = await _deviceCodeClient
                    .RequestDeviceCodeAsync(_clientId, ct).ConfigureAwait(false);
                tokenResponse = await _deviceCodeClient.PollForTokenAsync(
                        _clientId, deviceCode.DeviceCode, deviceCode.ExpiresIn,
                        deviceCode.Interval, ct)
                    .ConfigureAwait(false);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown authentication mode.");
        }

        return await CompleteAuthenticationAsync(tokenResponse, ct).ConfigureAwait(false);
    }

    private async Task<AuthSession> CompleteAuthenticationAsync(
        TokenResponse tokenResponse, CancellationToken ct)
    {
        var xboxAuth = await _tokenExchanger
            .AuthenticateWithXboxAsync(tokenResponse.AccessToken, ct).ConfigureAwait(false);
        var xstsAuth = await _tokenExchanger
            .AuthorizeWithXstsAsync(xboxAuth.Token, ct).ConfigureAwait(false);
        var minecraftAuth = await _tokenExchanger
            .LoginWithXboxAsync(xstsAuth, ct).ConfigureAwait(false);
        var profile = await _tokenExchanger
            .GetProfileAsync(minecraftAuth.AccessToken, ct).ConfigureAwait(false);

        var session = new AuthSession
        {
            Uuid = profile.Id,
            Username = profile.Name,
            AccessToken = minecraftAuth.AccessToken,
            RefreshToken = tokenResponse.RefreshToken ?? _cachedSession?.RefreshToken,
            UserType = "msa",
            ExpiryUtc = DateTimeOffset.UtcNow.AddSeconds(minecraftAuth.ExpiresIn),
        };

        _cachedSession = session;
        return session;
    }

    /// <summary>Drop the cached session.</summary>
    public Task LogoutAsync(CancellationToken ct = default)
    {
        _cachedSession = null;
        return Task.CompletedTask;
    }

    /// <summary>Whether a valid session is cached.</summary>
    public Task<bool> HasValidSessionAsync(CancellationToken ct = default)
    {
        return Task.FromResult(_cachedSession?.IsValid == true);
    }
}
