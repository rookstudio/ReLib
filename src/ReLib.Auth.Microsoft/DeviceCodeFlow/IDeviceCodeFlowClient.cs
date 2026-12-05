namespace ReLib.Auth.Microsoft.DeviceCodeFlow;

/// <summary>Callback invoked when device code is received from Microsoft.</summary>
public delegate void DeviceCodeCallback(string userCode, string verificationUri);

/// <summary>HTTP client for Microsoft OAuth device code flow.</summary>
public interface IDeviceCodeFlowClient
{
    /// <summary>Callback for user to visit URL and enter code.
    /// Can be set after construction for late-binding scenarios.</summary>
    DeviceCodeCallback? Callback { set; }

    /// <summary>Step 1: Request device code.</summary>
    Task<DeviceCodeResponse> RequestDeviceCodeAsync(string clientId, CancellationToken ct = default);

    /// <summary>Step 3: Poll for token with loop handling authorization_pending, expired_token, slow_down.</summary>
    Task<TokenResponse> PollForTokenAsync(string clientId, string deviceCode, int expiresIn, int interval, CancellationToken ct = default);
}
