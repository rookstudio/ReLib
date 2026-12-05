using System.Text.Json.Serialization;

namespace ReLib.Auth.ElyBy.Json;

/// <summary>Ely.by password auth request body.</summary>
public sealed record ElyByAuthRequest
{
    /// <summary>Account username or email.</summary>
    [JsonPropertyName("username")] public string Username { get; init; } = "";

    /// <summary>Account password.</summary>
    [JsonPropertyName("password")] public string Password { get; init; } = "";

    /// <summary>Optional client token.</summary>
    [JsonPropertyName("clientToken")] public string? ClientToken { get; init; }
}

/// <summary>Ely.by password auth response body.</summary>
public sealed record ElyByAuthResponse
{
    /// <summary>Session access token.</summary>
    [JsonPropertyName("accessToken")] public string AccessToken { get; init; } = "";

    /// <summary>Client token echoed by the server.</summary>
    [JsonPropertyName("clientToken")] public string ClientToken { get; init; } = "";

    /// <summary>The authenticated game profile.</summary>
    [JsonPropertyName("selectedProfile")] public ElyByProfile? SelectedProfile { get; init; }
}

/// <summary>Ely.by game profile.</summary>
public sealed record ElyByProfile
{
    /// <summary>Profile UUID.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = "";

    /// <summary>Player name.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";
}

// --- OAuth2 Device Code models ---

/// <summary>OAuth2 device-code grant response (verification instructions).</summary>
public sealed record OAuthDeviceCodeResponse
{
    /// <summary>User-facing code to enter at the verification URI.</summary>
    [JsonPropertyName("user_code")] public string UserCode { get; init; } = "";

    /// <summary>Opaque device code used for polling.</summary>
    [JsonPropertyName("device_code")] public string DeviceCode { get; init; } = "";

    /// <summary>Primary verification URI.</summary>
    [JsonPropertyName("verification_uri")] public string VerificationUri { get; init; } = "";

    /// <summary>Alternate verification URI.</summary>
    [JsonPropertyName("verification_url")] public string VerificationUrl { get; init; } = "";

    /// <summary>Seconds before the device code expires.</summary>
    [JsonPropertyName("expires_in")] public int ExpiresIn { get; init; }

    /// <summary>Polling interval in seconds.</summary>
    [JsonPropertyName("interval")] public int Interval { get; init; }
}

/// <summary>OAuth2 token endpoint response.</summary>
public sealed record OAuthTokenResponse
{
    /// <summary>Token type (usually "Bearer").</summary>
    [JsonPropertyName("token_type")] public string TokenType { get; init; } = "";

    /// <summary>Access token.</summary>
    [JsonPropertyName("access_token")] public string AccessToken { get; init; } = "";

    /// <summary>Optional refresh token.</summary>
    [JsonPropertyName("refresh_token")] public string? RefreshToken { get; init; }

    /// <summary>Access token lifetime in seconds.</summary>
    [JsonPropertyName("expires_in")] public int? ExpiresIn { get; init; }

    /// <summary>OAuth error code on failure (authorization_pending, slow_down, ...).</summary>
    [JsonPropertyName("error")] public string? Error { get; init; }
}

// --- Profile models ---

/// <summary>Ely.by OAuth user profile.</summary>
public sealed record ElyOAuthProfile
{
    /// <summary>Ely.by user id.</summary>
    [JsonPropertyName("id")] public int Id { get; init; }

    /// <summary>Username.</summary>
    [JsonPropertyName("username")] public string? Username { get; init; }

    /// <summary>Game UUID.</summary>
    [JsonPropertyName("uuid")] public string? Uuid { get; init; }
}

/// <summary>Yggdrasil-style session profile.</summary>
public sealed record YggdrasilSessionProfile
{
    /// <summary>Profile UUID.</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = "";

    /// <summary>Player name.</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>Profile properties (textures, etc.).</summary>
    [JsonPropertyName("properties")] public IReadOnlyList<YggdrasilProperty>? Properties { get; init; }
}

/// <summary>A single Yggdrasil profile property.</summary>
public sealed record YggdrasilProperty
{
    /// <summary>Property name (e.g. "textures").</summary>
    [JsonPropertyName("name")] public string Name { get; init; } = "";

    /// <summary>Property value (often base64-encoded).</summary>
    [JsonPropertyName("value")] public string Value { get; init; } = "";
}
