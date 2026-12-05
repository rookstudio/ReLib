namespace ReLib.Auth.Microsoft;

internal static class MicrosoftEndpoints
{
    public const string DeviceCodeUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode";
    public const string TokenUrl = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
    public const string XboxLiveAuthUrl = "https://user.auth.xboxlive.com/user/authenticate";
    public const string XboxRelyingParty = "http://auth.xboxlive.com";
    public const string XstsAuthUrl = "https://xsts.auth.xboxlive.com/xsts/authorize";
    public const string XstsRelyingParty = "rp://api.minecraftservices.com/";
    public const string MinecraftServicesAuthUrl = "https://api.minecraftservices.com/authentication/login_with_xbox";
    public const string MinecraftServicesProfileUrl = "https://api.minecraftservices.com/minecraft/profile";
}
