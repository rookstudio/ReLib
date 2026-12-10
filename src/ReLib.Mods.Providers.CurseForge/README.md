# ReLib.Mods.Providers.CurseForge

[![NuGet](https://img.shields.io/nuget/v/ReLib.Mods.Providers.CurseForge.svg)](https://www.nuget.org/packages/ReLib.Mods.Providers.CurseForge)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib.Mods.Providers.CurseForge.svg)](https://www.nuget.org/packages/ReLib.Mods.Providers.CurseForge)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

CurseForge API provider for ReLib.Mods — search, metadata, and download of mods.

## Install

```bash
dotnet add package ReLib.Mods.Providers.CurseForge
```

## Usage

```csharp
using ReLib.Mods.Abstractions;
using ReLib.Mods.Providers.CurseForge;

var apiKey = Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY")
    ?? throw new InvalidOperationException("Set CURSEFORGE_API_KEY.");
var provider = new CurseForgeModProvider(apiKey);
```

Create an API key through the official [CurseForge for Studios developer console](https://console.curseforge.com/).
Keep it in environment variables or a secret store; never commit it. The provider uses only
official API metadata and download URLs and does not construct CDN URLs for files whose authors
disabled third-party distribution. The string-key constructor owns its internally created
`HttpClient`; dispose the provider when the application shuts down.

## Contributing

See [CONTRIBUTING](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md).

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. This is an independent project; Mojang and
Microsoft are named only to describe the services it interoperates with.
