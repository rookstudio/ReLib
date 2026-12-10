# ReLib.Mods.Import

[![NuGet](https://img.shields.io/nuget/v/ReLib.Mods.Import.svg)](https://www.nuget.org/packages/ReLib.Mods.Import)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib.Mods.Import.svg)](https://www.nuget.org/packages/ReLib.Mods.Import)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

Modpack importers: MultiMC, MrPack, CurseForge, Technic.

## Install

```bash
dotnet add package ReLib.Mods.Import
```

## Usage

```csharp
using ReLib.Mods.Import.Importers;

using var http = new HttpClient();
var importer = new MultiMcImporter(http);
var result = await importer.TryImportAsync("pack.zip", "instances/imported");
```

The caller owns the supplied `HttpClient`. CurseForge packs require an official API key and use
only `downloadUrl` values returned by the CurseForge API:

```csharp
var apiKey = Environment.GetEnvironmentVariable("CURSEFORGE_API_KEY")
    ?? throw new InvalidOperationException("Set CURSEFORGE_API_KEY.");
var curseForge = new CurseForgeImporter(http, apiKey);
```

Create a key in the official [CurseForge developer console](https://console.curseforge.com/) and
never commit it. If a pack has no official download URL, the importer throws
`CurseForgeImportBlockedException`; the file must be resolved manually and no CDN URL is guessed.

## Contributing

See [CONTRIBUTING](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md).

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. This is an independent project; Mojang and
Microsoft are named only to describe the services it interoperates with.
