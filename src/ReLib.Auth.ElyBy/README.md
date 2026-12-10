# ReLib.Auth.ElyBy

[![NuGet](https://img.shields.io/nuget/v/ReLib.Auth.ElyBy.svg)](https://www.nuget.org/packages/ReLib.Auth.ElyBy)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib.Auth.ElyBy.svg)](https://www.nuget.org/packages/ReLib.Auth.ElyBy)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

Ely.by account authentication for Minecraft Java Edition.

## Install

```bash
dotnet add package ReLib.Auth.ElyBy
```

## Usage

```csharp
using ReLib;
using ReLib.Auth.ElyBy;

var clientId = Environment.GetEnvironmentVariable("RELIB_ELYBY_CLIENT_ID")
    ?? throw new InvalidOperationException("Set RELIB_ELYBY_CLIENT_ID.");
using var http = new HttpClient();
var auth = new ElyByAuthenticator(http, clientId);

var client = ReLibClientFactory.Create(new ReLibClientOptions
{
    Auth = new AuthConfig { Authenticator = auth },
});
```

`ElyByAuthenticator` does not own the supplied `HttpClient`; keep it alive for the provider
lifetime. `Silent` is cache-only, `Refresh` uses a saved OAuth refresh token without UI, and
`Interactive` runs the device-code flow. Store client IDs in configuration and never commit
passwords, access tokens, refresh tokens, or other credentials.

## Contributing

See [CONTRIBUTING](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md).

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. This is an independent project; Mojang and
Microsoft are named only to describe the services it interoperates with.
