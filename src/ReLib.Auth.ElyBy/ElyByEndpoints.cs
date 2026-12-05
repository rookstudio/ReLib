namespace ReLib.Auth.ElyBy;

internal static class ElyByEndpoints
{
    public const string AuthenticateUrl = "https://authserver.ely.by/auth/authenticate";
    public const string DeviceCodeUrl = "https://account.ely.by/api/oauth2/v1/devicecode";
    public const string OAuthTokenUrl = "https://account.ely.by/api/oauth2/v1/token";
    public const string SkinProfileUrl = "https://skinsystem.ely.by/profile";
    public const string ProfileUrl = "https://account.ely.by/api/account/v1/info";
}
