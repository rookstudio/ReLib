using System.Text.Json;
using ReLib.Auth.Microsoft;
using ReLib.Auth.Microsoft.Json;

namespace ReLib.Auth.Microsoft.DeviceCodeFlow;

/// <summary>HTTP client for Microsoft OAuth device code flow.</summary>
public sealed class DeviceCodeFlowClient : IDeviceCodeFlowClient
{
    private readonly HttpClient _http;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private DeviceCodeCallback? _callback;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <param name="http">HttpClient used for device-code requests.</param>
    /// <param name="callback">Optional callback to present the verification URL/code to the user.</param>
    public DeviceCodeFlowClient(
        HttpClient http,
        DeviceCodeCallback? callback = null)
        : this(http, callback, static (delay, ct) => Task.Delay(delay, ct))
    {
    }

    internal DeviceCodeFlowClient(
        HttpClient http,
        DeviceCodeCallback? callback,
        Func<TimeSpan, CancellationToken, Task> delayAsync)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _callback = callback;
        _delayAsync = delayAsync ?? throw new ArgumentNullException(nameof(delayAsync));
    }

    /// <summary>Callback invoked when the user needs to visit a URL and enter a code.
    /// Can be set after construction for late-binding scenarios.</summary>
    public DeviceCodeCallback? Callback
    {
        get => _callback;
        set => _callback = value;
    }

    /// <summary>Request a device code for the given client, invoking the callback.</summary>
    public async Task<DeviceCodeResponse> RequestDeviceCodeAsync(string clientId, CancellationToken ct = default)
    {
        using var content = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("client_id", clientId),
            new KeyValuePair<string, string>("scope", "XboxLive.signin offline_access"),
        });
        using var response = await _http.PostAsync(
            MicrosoftEndpoints.DeviceCodeUrl,
            content, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            throw new MicrosoftAuthException(
                $"Device code request failed (HTTP {(int)response.StatusCode}): {errorBody}");
        }

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var deviceCode = JsonSerializer.Deserialize<DeviceCodeResponse>(json, JsonOptions)
                         ?? throw new InvalidOperationException("Failed to parse device code response");

        _callback?.Invoke(deviceCode.UserCode, deviceCode.VerificationUri);
        return deviceCode;
    }

    /// <summary>Poll the token endpoint until the user completes authorization or the code expires.</summary>
    public async Task<TokenResponse> PollForTokenAsync(string clientId, string deviceCode, int expiresIn, int interval, CancellationToken ct = default)
    {
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(expiresIn));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
        var delay = TimeSpan.FromSeconds(Math.Max(interval, 5));

        while (!linkedCts.Token.IsCancellationRequested)
        {
            try
            {
                // Sleep inside the try: when the device code expires mid-sleep the OCE
                // is converted to MicrosoftAuthException below; a caller cancellation still
                // propagates as OperationCanceledException (token mismatch in the filter).
                await _delayAsync(delay, linkedCts.Token).ConfigureAwait(false);

                using var content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("client_id", clientId),
                    new KeyValuePair<string, string>("device_code", deviceCode),
                    new KeyValuePair<string, string>("grant_type", "urn:ietf:params:oauth:grant-type:device_code"),
                });
                using var response = await _http.PostAsync(
                    MicrosoftEndpoints.TokenUrl,
                    content, linkedCts.Token).ConfigureAwait(false);

                var json = await response.Content.ReadAsStringAsync(linkedCts.Token).ConfigureAwait(false);

                if (response.IsSuccessStatusCode)
                {
                    return JsonSerializer.Deserialize<TokenResponse>(json, JsonOptions)
                           ?? throw new InvalidOperationException("Failed to parse token response");
                }

                // Parse error from JSON body (token endpoint returns 400 for pending/errors)
                var errorResp = JsonSerializer.Deserialize<TokenResponse>(json, JsonOptions);
                if (errorResp?.Error == null)
                    throw new MicrosoftAuthException($"Token endpoint error (HTTP {(int)response.StatusCode})");

                switch (errorResp.Error)
                {
                    case "authorization_pending":
                        // Continue polling
                        break;
                    case "slow_down":
                        delay = delay.Add(TimeSpan.FromSeconds(5));
                        break;
                    case "expired_token":
                    case "bad_verification_code":
                        throw new MicrosoftAuthException(
                            $"Token error: {errorResp.Error}: {errorResp.ErrorDescription}");
                    default:
                        throw new MicrosoftAuthException(
                            $"Token error: {errorResp.Error}: {errorResp.ErrorDescription}");
                }
            }
            catch (OperationCanceledException) when (timeoutCts.Token.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new MicrosoftAuthException("Device code expired");
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested
                && !timeoutCts.Token.IsCancellationRequested)
            {
                // HttpClient.Timeout surfaces as TaskCanceledException. It is a transport
                // failure, not the user cancelling: keep polling until the device code expires.
            }
            catch (HttpRequestException)
            {
                // Transient error — retry
            }
        }

        // Reaching here means the loop was cut short by token cancellation. A caller's
        // own cancel must propagate as OperationCanceledException, not be misreported as
        // an auth flow error.
        if (ct.IsCancellationRequested)
            throw new OperationCanceledException(ct);
        throw new MicrosoftAuthException("Device code flow cancelled");
    }

    internal async Task<TokenResponse> RefreshTokenAsync(
        string clientId, string refreshToken, CancellationToken ct = default)
    {
        using var content = new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("client_id", clientId),
            new KeyValuePair<string, string>("refresh_token", refreshToken),
            new KeyValuePair<string, string>("grant_type", "refresh_token"),
            new KeyValuePair<string, string>("scope", "XboxLive.signin offline_access"),
        });
        using var response = await _http.PostAsync(
            MicrosoftEndpoints.TokenUrl, content, ct).ConfigureAwait(false);
        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            var error = JsonSerializer.Deserialize<TokenResponse>(json, JsonOptions);
            throw new MicrosoftAuthException(
                $"Refresh token grant failed: {error?.Error ?? $"HTTP {(int)response.StatusCode}"}: {error?.ErrorDescription}");
        }

        var token = JsonSerializer.Deserialize<TokenResponse>(json, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to parse refresh token response");
        if (string.IsNullOrWhiteSpace(token.AccessToken))
            throw new MicrosoftAuthException("Refresh token grant returned no access token.");
        return token;
    }
}
