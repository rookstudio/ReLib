using System.Text.Json.Serialization;

namespace ReLib.Auth.Microsoft.Json;

/// <summary>Microsoft OAuth2 device-code grant response.</summary>
public sealed record DeviceCodeResponse
{
    /// <summary>User-facing code to enter at the verification URI.</summary>
    [JsonPropertyName("user_code")] public string UserCode { get; init; } = "";

    /// <summary>Opaque device code used for polling.</summary>
    [JsonPropertyName("device_code")] public string DeviceCode { get; init; } = "";

    /// <summary>Verification URI the user must visit.</summary>
    [JsonPropertyName("verification_uri")] public string VerificationUri { get; init; } = "";

    /// <summary>Seconds before the device code expires.</summary>
    [JsonPropertyName("expires_in")] public int ExpiresIn { get; init; }

    /// <summary>Polling interval in seconds.</summary>
    [JsonPropertyName("interval")] public int Interval { get; init; }
}

/// <summary>Microsoft OAuth2 token endpoint response.</summary>
public sealed record TokenResponse
{
    /// <summary>Access token.</summary>
    [JsonPropertyName("access_token")] public string AccessToken { get; init; } = "";

    /// <summary>Optional refresh token.</summary>
    [JsonPropertyName("refresh_token")] public string? RefreshToken { get; init; }

    /// <summary>Access token lifetime in seconds.</summary>
    [JsonPropertyName("expires_in")] public int ExpiresIn { get; init; }

    /// <summary>OAuth error code on failure.</summary>
    [JsonPropertyName("error")] public string? Error { get; init; }

    /// <summary>Human-readable error description.</summary>
    [JsonPropertyName("error_description")] public string? ErrorDescription { get; init; }
}

/// <summary>Xbox Live authenticate response.</summary>
public sealed record XboxAuthResponse
{
    /// <summary>Xbox token.</summary>
    [JsonPropertyName("Token")] public string Token { get; init; } = "";

    /// <summary>Decoded claims.</summary>
    [JsonPropertyName("DisplayClaims")] public XboxDisplayClaims? DisplayClaims { get; init; }
}

/// <summary>Xbox auth display claims (user hash).</summary>
public sealed record XboxDisplayClaims
{
    /// <summary>Xbox user infos.</summary>
    [JsonPropertyName("xui")] public List<XboxUserInfo>? Xui { get; init; }
}

/// <summary>Xbox user info containing the user hash (uhs).</summary>
public sealed record XboxUserInfo
{
    /// <summary>Xbox user hash, needed for the XSTS exchange.</summary>
    [JsonPropertyName("uhs")] public string? Uhs { get; init; }
}

/// <summary>XSTS authorize response.</summary>
public sealed record XstsAuthResponse
{
    /// <summary>XSTS token.</summary>
    [JsonPropertyName("Token")] public string Token { get; init; } = "";

    /// <summary>Decoded claims.</summary>
    [JsonPropertyName("DisplayClaims")] public XstsDisplayClaims? DisplayClaims { get; init; }
}

/// <summary>XSTS display claims (user hash).</summary>
public sealed record XstsDisplayClaims
{
    /// <summary>Xbox user infos.</summary>
    [JsonPropertyName("xui")] public List<XboxUserInfo>? Xui { get; init; }
}

/// <summary>Minecraft services login response.</summary>
public sealed record MinecraftAuthResponse
{
    /// <summary>Minecraft access token.</summary>
    [JsonPropertyName("access_token")] public string AccessToken { get; init; } = "";

    /// <summary>Access token lifetime in seconds.</summary>
    [JsonPropertyName("expires_in")] public int ExpiresIn { get; init; }
}

/// <summary>Minecraft profile response.</summary>
public sealed record MinecraftProfileResponse
{
    /// <summary>Profile UUID.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = "";

    /// <summary>Player name.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";
}
