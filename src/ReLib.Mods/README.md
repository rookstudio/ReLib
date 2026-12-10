# ReLib.Mods

[![NuGet](https://img.shields.io/nuget/v/ReLib.Mods.svg)](https://www.nuget.org/packages/ReLib.Mods)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib.Mods.svg)](https://www.nuget.org/packages/ReLib.Mods)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

Mod management for Minecraft launchers: search, metadata extraction, install, and removal.

## Install

```bash
dotnet add package ReLib.Mods
```

## Usage

```csharp
using ReLib.Mods;
using ReLib.Mods.Abstractions;

// provider comes from a ReLib.Mods.Providers.* package (Modrinth, CurseForge).
var modManager = new ModManager([provider], http, new ReLibModsConfig());

// Search is a provider operation; install / list / remove are manager operations.
var results = await provider.SearchAsync("sodium", mcVersion: "1.20.4", loader: "fabric");
await modManager.InstallModAsync(
    provider, results[0].ProjectId, fileId: null,
    mcVersion: "1.20.4", loader: "fabric", modsDir: "instances/1.20.4/mods");
```

## Contributing

See [CONTRIBUTING](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md).

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. This is an independent project; Mojang and
Microsoft are named only to describe the services it interoperates with.
