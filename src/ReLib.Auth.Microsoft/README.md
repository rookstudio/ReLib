# ReLib.Auth.Microsoft

[![NuGet](https://img.shields.io/nuget/v/ReLib.Auth.Microsoft.svg)](https://www.nuget.org/packages/ReLib.Auth.Microsoft)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib.Auth.Microsoft.svg)](https://www.nuget.org/packages/ReLib.Auth.Microsoft)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

Microsoft account authentication (OAuth 2.0 device-code flow) for Minecraft Java Edition.

## Install

```bash
dotnet add package ReLib.Auth.Microsoft
```

## Usage

```csharp
using ReLib;
using ReLib.Auth.Microsoft;

var clientId = Environment.GetEnvironmentVariable("RELIB_MICROSOFT_CLIENT_ID")
    ?? throw new InvalidOperationException("Set RELIB_MICROSOFT_CLIENT_ID.");
using var http = new HttpClient();
var auth = new MicrosoftAuthenticator(http, clientId);

var client = ReLibClientFactory.Create(new ReLibClientOptions
{
    Auth = new AuthConfig { Authenticator = auth },
});
```

`MicrosoftAuthenticator` does not own the supplied `HttpClient`; keep it alive for the
provider lifetime and dispose it in the application composition root. `Silent` is cache-only,
`Refresh` uses a saved refresh token without UI, and `Interactive` invokes the device-code
callback. Register the Azure application for device-code/public-client authentication. Never
commit client secrets or access/refresh tokens.

## Contributing

See [CONTRIBUTING](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md).

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. This is an independent project; Mojang and
Microsoft are named only to describe the services it interoperates with.
