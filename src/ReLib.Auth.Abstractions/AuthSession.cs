namespace ReLib.Auth.Abstractions;

/// <summary>Authenticated user session.</summary>
public sealed record AuthSession
{
    /// <summary>Minecraft player UUID (dash format).</summary>
    public required string Uuid { get; init; }

    /// <summary>Minecraft player username.</summary>
    public required string Username { get; init; }

    /// <summary>Minecraft access token (used for joining server).</summary>
    public required string AccessToken { get; init; }

    /// <summary>OAuth refresh token for session renewal. null = not refreshable.</summary>
    public string? RefreshToken { get; init; }

    /// <summary>Player skin texture URL. null = unknown.</summary>
    public string? SkinUrl { get; init; }

    /// <summary>Skin model: "slim" or null (classic/steve).</summary>
    public string? SkinModel { get; init; }

    /// <summary>Provider-defined user type. Common values include <c>mojang</c>, <c>msa</c>,
    /// and <c>elyby</c>; third-party providers may use other stable values.</summary>
    public string? UserType { get; init; }

    /// <summary>Extra claims from identity provider for PlaceholderContext.</summary>
    public IReadOnlyDictionary<string, string>? ExtraClaims { get; init; }

    /// <summary>Expiry time (UTC). null = never expires.</summary>
    public DateTimeOffset? ExpiryUtc { get; init; }

    /// <summary>Returns true if token is still valid (within 5 min buffer before expiry).</summary>
    public bool IsValid => !ExpiryUtc.HasValue || DateTimeOffset.UtcNow < ExpiryUtc.Value.AddMinutes(-5);
}
