using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ReLib.Auth.Abstractions;
using ReLib.Auth.ElyBy.Json;

namespace ReLib.Auth.ElyBy;

/// <summary>Callback invoked when device code is received from Ely.by.</summary>
public delegate void ElyByDeviceCodeCallback(string userCode, string verificationUri);

/// <summary>Authenticator for ElyBy (ely.by) authentication server using OAuth2 device code flow.</summary>
public sealed class ElyByAuthenticator : IAuthenticator
{
    private readonly HttpClient _http;
    private readonly string _clientId;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    // Yggdrasil authserver client token — stable per authenticator instance so the
    // access token can later be refreshed/invalidated against the same client.
    private readonly string _clientToken = Guid.NewGuid().ToString("N");
    private ElyByDeviceCodeCallback? _callback;
    private AuthSession? _cachedSession;

    private static readonly JsonSerializerOptions SnakeCaseOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <param name="http">HttpClient used for all Ely.by requests.</param>
    /// <param name="clientId">Ely.by OAuth application (client) id.</param>
    /// <param name="callback">Optional callback to present the device-code URL to the user.</param>
    public ElyByAuthenticator(
        HttpClient http,
        string clientId,
        ElyByDeviceCodeCallback? callback = null)
        : this(http, clientId, callback, static (delay, ct) => Task.Delay(delay, ct))
    {
    }

    internal ElyByAuthenticator(
        HttpClient http,
        string clientId,
        ElyByDeviceCodeCallback? callback,
        Func<TimeSpan, CancellationToken, Task> delayAsync)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _clientId = clientId ?? throw new ArgumentNullException(nameof(clientId));
        _callback = callback;
        _delayAsync = delayAsync ?? throw new ArgumentNullException(nameof(delayAsync));
    }

    /// <summary>Callback invoked when the user needs to visit a URL and enter a code.
    /// Set before AuthenticateAsync if not provided in constructor.</summary>
    public ElyByDeviceCodeCallback? Callback
    {
        get => _callback;
        set => _callback = value;
    }

    /// <summary>Authenticate with an Ely.by username/email and password (Yggdrasil
    /// authserver flow).</summary>
    /// <remarks>For two-factor protected accounts the server answers with
    /// <see cref="ElyByTwoFactorRequiredException"/>; retry with
    /// <c>password + ":" + totpCode</c> as the password. The returned session is cached,
    /// so a subsequent <see cref="AuthenticateAsync(AuthenticateMode, CancellationToken)"/>
    /// with <see cref="AuthenticateMode.Silent"/> reuses it while valid.</remarks>
    /// <param name="username">Account nickname or e-mail.</param>
    /// <param name="password">Account password (optionally <c>password:TOTP</c>).</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<AuthSession> AuthenticateAsync(
        string username, string password, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username))
            throw new ArgumentException("Username is required.", nameof(username));
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("Password is required.", nameof(password));

        // Yggdrasil authserver protocol: POST /auth/authenticate
        var payload = new ElyByAuthRequest
        {
            Username = username,
            Password = password,
            ClientToken = _clientToken,
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, ElyByEndpoints.AuthenticateUrl)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload, SnakeCaseOptions), Encoding.UTF8, "application/json"),
        };

        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw await BuildPasswordErrorAsync(response, ct).ConfigureAwait(false);

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var auth = JsonSerializer.Deserialize<ElyByAuthResponse>(json, SnakeCaseOptions);
        if (auth == null || string.IsNullOrEmpty(auth.AccessToken))
            throw new ElyByAuthException("Failed to parse Ely.by auth response.");

        var profile = auth.SelectedProfile;
        if (profile == null)
            throw new ElyByAuthException("Ely.by auth response did not include a game profile.");

        var (skinUrl, skinModel) = await FetchSkinAsync(profile.Name, ct).ConfigureAwait(false);

        var session = new AuthSession
        {
            Uuid = NormalizeUuid(profile.Id),
            Username = profile.Name,
            AccessToken = auth.AccessToken,
            SkinUrl = skinUrl,
            SkinModel = skinModel,
            UserType = "elyby",
            ExpiryUtc = ExtractJwtExpiry(auth.AccessToken),
        };

        _cachedSession = session;
        return session;
    }

    /// <summary>Build the typed authentication error from a non-success authserver response,
    /// carrying the server's <c>errorMessage</c> (2FA notices included).</summary>
    private static async Task<Exception> BuildPasswordErrorAsync(
        HttpResponseMessage response, CancellationToken ct)
    {
        var message = $"Ely.by authentication failed (HTTP {(int)response.StatusCode}).";

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                var errorMessage = root.TryGetProperty("errorMessage", out var em) ? em.GetString() : null;
                if (string.IsNullOrWhiteSpace(errorMessage))
                    errorMessage = root.TryGetProperty("error", out var er) ? er.GetString() : null;
                if (!string.IsNullOrWhiteSpace(errorMessage))
                    message = errorMessage;
            }
            catch (JsonException)
            {
                // Non-JSON error body — keep the generic message
            }
        }

        if (message.Contains("two factor", StringComparison.OrdinalIgnoreCase))
            return new ElyByTwoFactorRequiredException(message);
        return new ElyByAuthException(message);
    }

    /// <summary>Authenticate according to the requested mode. Silent mode only returns a valid
    /// cached session; refresh mode uses its OAuth refresh token without invoking the callback;
    /// interactive mode runs the device-code flow.</summary>
    public async Task<AuthSession> AuthenticateAsync(
        AuthenticateMode mode = AuthenticateMode.Interactive,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        OAuthTokenResponse tokenResp;
        switch (mode)
        {
            case AuthenticateMode.Silent:
                if (_cachedSession?.IsValid == true)
                    return _cachedSession;
                throw new AuthSessionUnavailableException(
                    "No valid cached Ely.by session is available for silent authentication.");

            case AuthenticateMode.Refresh:
                if (string.IsNullOrWhiteSpace(_cachedSession?.RefreshToken))
                {
                    throw new AuthRefreshUnavailableException(
                        "The cached Ely.by session has no OAuth refresh token.");
                }
                tokenResp = await RefreshTokenAsync(_cachedSession.RefreshToken, ct)
                    .ConfigureAwait(false);
                break;

            case AuthenticateMode.Interactive:
                var deviceCodeResp = await RequestDeviceCodeAsync(ct).ConfigureAwait(false);
                Callback?.Invoke(deviceCodeResp.UserCode, deviceCodeResp.VerificationUri);
                tokenResp = await PollForTokenAsync(
                        deviceCodeResp.DeviceCode, deviceCodeResp.ExpiresIn,
                        deviceCodeResp.Interval, ct)
                    .ConfigureAwait(false);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown authentication mode.");
        }

        var session = await FetchProfileAsync(
            tokenResp.AccessToken,
            tokenResp.RefreshToken ?? _cachedSession?.RefreshToken,
            tokenResp.ExpiresIn,
            ct).ConfigureAwait(false);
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

    private async Task<OAuthDeviceCodeResponse> RequestDeviceCodeAsync(CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = _clientId,
            ["scope"] = "account_info minecraft_server_session offline_access",
        };

        using var formContent = new FormUrlEncodedContent(form);
        using var response = await _http.PostAsync(
            ElyByEndpoints.DeviceCodeUrl, formContent, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<OAuthDeviceCodeResponse>(json, SnakeCaseOptions)
               ?? throw new InvalidOperationException("Failed to parse device code response");
    }

    private async Task<OAuthTokenResponse> PollForTokenAsync(
        string deviceCode, int expiresIn, int interval, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = _clientId,
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            ["device_code"] = deviceCode,
        };

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(expiresIn));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var delay = TimeSpan.FromSeconds(Math.Max(interval, 5));

        while (!linkedCts.Token.IsCancellationRequested)
        {
            try
            {
                // Sleep inside the try: when the device code expires mid-sleep the OCE
                // is converted to ElyByAuthException below; a caller cancellation still
                // propagates as OperationCanceledException (token mismatch in the filter).
                await _delayAsync(delay, linkedCts.Token).ConfigureAwait(false);

                using var formContent = new FormUrlEncodedContent(form);
                using var response = await _http.PostAsync(
                    ElyByEndpoints.OAuthTokenUrl, formContent, linkedCts.Token).ConfigureAwait(false);

                var json = await response.Content.ReadAsStringAsync(linkedCts.Token).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    return JsonSerializer.Deserialize<OAuthTokenResponse>(json, SnakeCaseOptions)
                           ?? throw new InvalidOperationException("Failed to parse OAuth token response");
                }

                // Parse error from JSON body
                var errorResp = JsonSerializer.Deserialize<OAuthTokenResponse>(json, SnakeCaseOptions);
                if (string.IsNullOrEmpty(errorResp?.Error))
                    throw new ElyByAuthException($"Token endpoint error (HTTP {(int)response.StatusCode})");

                switch (errorResp.Error)
                {
                    case "authorization_pending":
                        // Continue polling
                        break;
                    case "slow_down":
                        delay = delay.Add(TimeSpan.FromSeconds(5));
                        break;
                    case "expired_token":
                        throw new ElyByAuthException("Device code expired");
                    default:
                        throw new ElyByAuthException($"Token error: {errorResp.Error}");
                }
            }
            catch (OperationCanceledException) when (timeoutCts.Token.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new ElyByAuthException("Device code expired");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested
                && !timeoutCts.Token.IsCancellationRequested)
            {
                // HttpClient.Timeout surfaces as TaskCanceledException; retry like any other
                // transient transport failure until the device code expires.
            }
            catch (HttpRequestException)
            {
                // Transient error — retry
            }
        }

        // A caller's own cancel must propagate as OperationCanceledException, not be
        // mis-reported as an auth flow error.
        if (ct.IsCancellationRequested)
            throw new OperationCanceledException(ct);
        throw new ElyByAuthException("Device code flow cancelled");
    }

    private async Task<OAuthTokenResponse> RefreshTokenAsync(
        string refreshToken, CancellationToken ct)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = _clientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["scope"] = "account_info minecraft_server_session offline_access",
        };
        using var content = new FormUrlEncodedContent(form);
        using var response = await _http.PostAsync(
            ElyByEndpoints.OAuthTokenUrl, content, ct).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var error = JsonSerializer.Deserialize<OAuthTokenResponse>(json, SnakeCaseOptions);
            throw new ElyByAuthException(
                $"Refresh token grant failed: {error?.Error ?? $"HTTP {(int)response.StatusCode}"}.");
        }

        var token = JsonSerializer.Deserialize<OAuthTokenResponse>(json, SnakeCaseOptions)
                    ?? throw new InvalidOperationException("Failed to parse refresh token response");
        if (string.IsNullOrWhiteSpace(token.AccessToken))
            throw new ElyByAuthException("Refresh token grant returned no access token.");
        return token;
    }

    private async Task<AuthSession> FetchProfileAsync(
        string accessToken, string? refreshToken, int? expiresIn, CancellationToken ct)
    {
        // 1. Get basic profile from OAuth API
        using var request = new HttpRequestMessage(HttpMethod.Get, ElyByEndpoints.ProfileUrl);
        request.Headers.Authorization = new("Bearer", accessToken);

        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new AuthTokenExpiredException("Ely.by access token expired or revoked.");
        response.EnsureSuccessStatusCode();

        var profileJson = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var oauthProfile = JsonSerializer.Deserialize<ElyOAuthProfile>(profileJson, SnakeCaseOptions)
                           ?? throw new InvalidOperationException("Failed to parse OAuth profile");

        var uuid = oauthProfile.Uuid;
        if (string.IsNullOrWhiteSpace(uuid))
            throw new ElyByAuthException(
                $"Ely.by account {oauthProfile.Id.ToString(CultureInfo.InvariantCulture)} has no game profile UUID.");
        var username = oauthProfile.Username;
        if (string.IsNullOrWhiteSpace(username))
            throw new ElyByAuthException("Ely.by account profile did not include a username.");

        var normalizedUuid = NormalizeUuid(uuid);

        // 2. Fetch skin from Yggdrasil session server
        var (skinUrl, skinModel) = await FetchSkinAsync(username, ct).ConfigureAwait(false);

        var session = new AuthSession
        {
            Uuid = normalizedUuid,
            Username = username,
            AccessToken = accessToken,
            RefreshToken = refreshToken,
            SkinUrl = skinUrl,
            SkinModel = skinModel,
            UserType = "elyby",
            ExpiryUtc = expiresIn.HasValue
                ? DateTimeOffset.UtcNow.AddSeconds(expiresIn.Value)
                : null,
        };

        return session;
    }

    /// <summary>Fetch the public skin profile (textures) for a player name from the
    /// Yggdrasil session server. Returns (null, null) when the player has no skin or
    /// the lookup fails — the skin is optional metadata.</summary>
    private async Task<(string? url, string? model)> FetchSkinAsync(string username, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(username))
            return (null, null);

        try
        {
            using var skinRequest = new HttpRequestMessage(HttpMethod.Get,
                $"{ElyByEndpoints.SkinProfileUrl}/{Uri.EscapeDataString(username)}");
            using var skinResponse = await _http.SendAsync(skinRequest, ct).ConfigureAwait(false);
            if (!skinResponse.IsSuccessStatusCode)
                return (null, null);

            var skinJson = await skinResponse.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var skinProfile = JsonSerializer.Deserialize<YggdrasilSessionProfile>(skinJson, SnakeCaseOptions);
            if (skinProfile?.Properties == null)
                return (null, null);

            foreach (var prop in skinProfile.Properties)
            {
                if (prop.Name == "textures")
                    return ExtractTextures(prop.Value);
            }
            return (null, null);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Skin data is optional. A DNS failure, timeout or malformed texture payload must
            // not turn valid credentials into a failed login; caller cancellation still does.
            return (null, null);
        }
    }

    /// <summary>Extract the JWT <c>exp</c> claim (Ely.by authserver tokens are JWTs).
    /// Returns null when the token is not a parseable JWT — the session then has no
    /// known expiry and is treated as valid until a server-side rejection.</summary>
    private static DateTimeOffset? ExtractJwtExpiry(string accessToken)
    {
        var parts = accessToken.Split('.');
        if (parts.Length < 3)
            return null;

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }

            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            if (doc.RootElement.TryGetProperty("exp", out var exp) && exp.TryGetInt64(out var seconds))
                return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        catch
        {
            // Not a base64url JSON payload — not a JWT, no known expiry
        }
        return null;
    }

    /// <summary>Normalize a Yggdrasil profile id to the dashed UUID format used by
    /// <see cref="AuthSession.Uuid"/> (the authserver returns dashless ids).</summary>
    private static string NormalizeUuid(string id)
    {
        if (id.Length == 32 && Guid.TryParseExact(id, "N", out var guid))
            return guid.ToString("D");
        return id;
    }

    internal static (string? url, string? model) ExtractTextures(string base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
            return (null, null);

        try
        {
            var decodedBytes = Convert.FromBase64String(base64);
            var json = Encoding.UTF8.GetString(decodedBytes);
            using var texturesDoc = JsonDocument.Parse(json);

            if (!texturesDoc.RootElement.TryGetProperty("textures", out var textures))
                return (null, null);

            if (!textures.TryGetProperty("SKIN", out var skin))
                return (null, null);

            var url = skin.GetProperty("url").GetString();

            string? model = null;
            if (skin.TryGetProperty("metadata", out var metadata)
                && metadata.TryGetProperty("model", out var modelProp)
                && modelProp.GetString() == "slim")
            {
                model = "slim";
            }

            return (url, model);
        }
        catch
        {
            return (null, null);
        }
    }
}
