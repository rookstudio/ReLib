# ReLib.Meta.Sources

[![NuGet](https://img.shields.io/nuget/v/ReLib.Meta.Sources.MetaLauncher.svg)](https://www.nuget.org/packages/ReLib.Meta.Sources.MetaLauncher)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib.Meta.Sources.MetaLauncher.svg)](https://www.nuget.org/packages/ReLib.Meta.Sources.MetaLauncher)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

Metadata sources for ReLib: the **meta-launcher** source (MultiMC-lineage meta-repository, ElyPrism fork of PrismLauncher's meta-launcher, covering vanilla + all mod loaders) and the **Upstream** source (Mojang piston-meta + Fabric/Quilt/Forge/NeoForge/LiteLoader loader APIs).

## Install

```bash
dotnet add package ReLib.Meta.Sources.MetaLauncher
dotnet add package ReLib.Meta.Sources.Upstream
```

## Usage

```csharp
using ReLib;
using ReLib.Meta.Sources.MetaLauncher;
using ReLib.Meta.Sources.MetaLauncher.Client;

var source = new MetaLauncherSource(new MetaLauncherHttpClient(http));

var client = ReLibClientFactory.Create(new ReLibClientOptions
{
    Meta = new MetaConfig { Source = source },
});
```

## Contributing

See [CONTRIBUTING](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md).

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. This is an independent project; Mojang and
Microsoft are named only to describe the services it interoperates with.
