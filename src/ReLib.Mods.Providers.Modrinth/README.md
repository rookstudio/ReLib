# ReLib.Mods.Providers.Modrinth

[![NuGet](https://img.shields.io/nuget/v/ReLib.Mods.Providers.Modrinth.svg)](https://www.nuget.org/packages/ReLib.Mods.Providers.Modrinth)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib.Mods.Providers.Modrinth.svg)](https://www.nuget.org/packages/ReLib.Mods.Providers.Modrinth)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

Modrinth API provider for ReLib.Mods — search, metadata, and download of mods.

## Install

```bash
dotnet add package ReLib.Mods.Providers.Modrinth
```

## Usage

```csharp
var provider = new ModrinthModProvider(http, new ReLibModsConfig { EnableSearchCache = true });
```

## Contributing

See [CONTRIBUTING](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md).

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. This is an independent project; Mojang and
Microsoft are named only to describe the services it interoperates with.
