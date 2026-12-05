using System.Text.Json;
using ReLib.Auth.Microsoft;
using ReLib.Auth.Microsoft.Json;

namespace ReLib.Auth.Microsoft.XboxLive;

/// <summary>Exchanges MSA tokens through the Xbox Live authentication chain.</summary>
public sealed class XboxLiveTokenExchanger
{
    private readonly HttpClient _http;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <param name="http">HttpClient used for Xbox Live and Minecraft service calls.</param>
    public XboxLiveTokenExchanger(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    /// <summary>Step 4: Exchange MSA access token for Xbox Live token.</summary>
    public async Task<XboxAuthResponse> AuthenticateWithXboxAsync(string msaToken, CancellationToken ct = default)
    {
        var payload = new
        {
            RelyingParty = MicrosoftEndpoints.XboxRelyingParty,
            TokenType = "JWT",
            Properties = new
            {
                AuthMethod = "RPS",
                SiteName = "user.auth.xboxlive.com",
                // The Xbox Live API requires the OAuth ticket prefixed with "d=" —
                // omitting it is rejected with HTTP 400.
                RpsTicket = $"d={msaToken}",
            },
        };

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(
            MicrosoftEndpoints.XboxLiveAuthUrl,
            content, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "Xbox Live authentication", ct).ConfigureAwait(false);

        var responseJson = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<XboxAuthResponse>(responseJson, JsonOptions)
               ?? throw new InvalidOperationException("Failed to parse Xbox auth response");
    }

    /// <summary>Step 5: Exchange Xbox Live token for XSTS token.</summary>
    public async Task<XstsAuthResponse> AuthorizeWithXstsAsync(string xboxToken, CancellationToken ct = default)
    {
        var payload = new
        {
            RelyingParty = MicrosoftEndpoints.XstsRelyingParty,
            TokenType = "JWT",
            Properties = new
            {
                SandboxId = "RETAIL",
                UserTokens = new[] { xboxToken },
            },
        };

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(
            MicrosoftEndpoints.XstsAuthUrl,
            content, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "XSTS authorization", ct).ConfigureAwait(false);

        var responseJson = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<XstsAuthResponse>(responseJson, JsonOptions)
               ?? throw new InvalidOperationException("Failed to parse XSTS auth response");
    }

    /// <summary>Step 6: Exchange XSTS token for Minecraft access token.</summary>
    /// <param name="xsts">XSTS authorization response (carries the user hash).</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<MinecraftAuthResponse> LoginWithXboxAsync(XstsAuthResponse xsts, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(xsts);

        // The identity token requires the XSTS user hash prefix: "XBL3.0 x=<uhs>;<token>" —
        // the endpoint rejects the bare token with HTTP 401.
        var uhs = xsts.DisplayClaims?.Xui?.FirstOrDefault()?.Uhs;
        if (string.IsNullOrEmpty(uhs))
            throw new MicrosoftAuthException("XSTS response did not include the user hash (uhs).");

        var payload = new
        {
            identityToken = $"XBL3.0 x={uhs};{xsts.Token}",
        };

        var json = JsonSerializer.Serialize(payload);
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        using var response = await _http.PostAsync(
            MicrosoftEndpoints.MinecraftServicesAuthUrl,
            content, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "Minecraft services login", ct).ConfigureAwait(false);

        var responseJson = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<MinecraftAuthResponse>(responseJson, JsonOptions)
               ?? throw new InvalidOperationException("Failed to parse Minecraft auth response");
    }

    /// <summary>Step 7: Get Minecraft profile.</summary>
    public async Task<MinecraftProfileResponse> GetProfileAsync(string minecraftToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, MicrosoftEndpoints.MinecraftServicesProfileUrl);
        request.Headers.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", minecraftToken);

        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(response, "Minecraft profile", ct).ConfigureAwait(false);

        var json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<MinecraftProfileResponse>(json, JsonOptions)
               ?? throw new InvalidOperationException("Failed to parse Minecraft profile response");
    }

    /// <summary>Throw <see cref="MicrosoftAuthException"/> carrying the response body when an
    /// Xbox/Minecraft endpoint fails. The body holds the actionable error — XErr codes,
    /// <c>error_description</c>, <c>Message</c> — which a bare HttpRequestException discards.</summary>
    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response, string context, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return;

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var detail = string.IsNullOrWhiteSpace(body) ? "" : $": {body}";
        throw new MicrosoftAuthException(
            $"{context} failed (HTTP {(int)response.StatusCode}){detail}");
    }
}
