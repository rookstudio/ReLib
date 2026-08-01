# ReLib

[![NuGet](https://img.shields.io/nuget/v/ReLib?label=ReLib)](https://www.nuget.org/packages/ReLib)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib)](https://www.nuget.org/packages/ReLib)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

A .NET 10 library for resolving, installing, and launching **Minecraft Java Edition** with
support for vanilla and every major mod loader — Forge, NeoForge, Fabric, Quilt, LiteLoader.

ReLib is built as a library, not a launcher: you keep full control of the UI, storage layout,
and authentication while ReLib owns the hard parts (metadata resolution, file installation,
Java runtime management, and process launching).

## Features

- **Metadata resolution** — resolves version + loader dependency graphs from pluggable sources
  (meta-launcher meta (ElyPrism fork of PrismLauncher's meta-launcher), Mojang piston-meta) and merges
  them into a single `LaunchProfile`.
- **Parallel installation** — TPL-Dataflow download pipeline with SHA-1 verification, retries,
  atomic renames, and per-file / per-byte progress reporting.
- **Java runtime management** — detects local runtimes (registry, `/usr/lib/jvm`, `JAVA_HOME`,
  `PATH`) and can install missing runtimes from Mojang or Adoptium.
- **Launch tiers** — one strategy per mechanism: plain classpath (vanilla/Fabric/Quilt),
  LaunchWrapper (legacy Forge/LiteLoader), and ModLauncher (modern Forge/NeoForge).
- **Pluggable auth** — Microsoft (device-code OAuth), Ely.by; offline play via the ReLib.Auth.Offline package + explicit authenticator registration.
- **Mod loading** — metadata providers for Modrinth and CurseForge, plus modpack importers
  (mrpack, MultiMC, CurseForge, Technic).

## Install

```bash
dotnet add package ReLib
```

The library is **net10.0-only** — the engine deliberately uses modern APIs rather than
multi-targeting an older baseline.

## Quickstart

```csharp
using ReLib;
using ReLib.Auth.Abstractions;
using ReLib.Meta.Abstractions;
using ReLib.Meta.Abstractions.Sourcing;

// 1. Shared HTTP + meta source (meta-launcher index covers vanilla + loaders)
var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
var source = new ReLib.Meta.Sources.MetaLauncher.MetaLauncherSource(
    new ReLib.Meta.Sources.MetaLauncher.Client.MetaLauncherHttpClient(http));

var client = ReLibClientFactory.Create(new ReLibConfig
{
    Meta = new MetaConfig { Source = source },
    Paths = new PathsConfig
    {
        GameDirectory = "instances/1.20.4",
        LibrariesDirectory = "libraries",
        NativesDirectory = "instances/1.20.4/natives",
        AssetsDirectory = "assets",
        RuntimeDirectory = "runtime",
    },
    Auth = new AuthConfig
    {
        Session = new AuthSession
        {
            Username = "Player",
            AccessToken = "offline",
            Uuid = "00000000-0000-0000-0000-000000000000",
            UserType = "mojang",
        },
    },
});

// 2. Resolve the dependency graph (Minecraft + optional loader) into a LaunchProfile
var roots = new[]
{
    new MetaComponentRef { Uid = WellKnownUids.Minecraft, Version = "1.20.4" },
};
var profile = await client.ResolveAsync(roots);

// 3. Install game files (libraries, assets, natives, client JAR)
await client.InstallAsync(roots, ct: CancellationToken.None);

// 4. Resolve a session and build the placeholder context
var session = await client.ResolveSessionAsync();
var context = await client.BuildContextAsync(profile, session, "1.20.4");

// 5. Launch — waitForExit: false starts the game detached
var result = await client.LaunchAsync(profile, context, waitForExit: false);
Console.WriteLine($"Started: {result.Started}, ExitCode: {result.ExitCode}");
```

## Documentation

- **Launcher pipeline** — `resolve → install → launch` is the reference flow.
  A complete working sample lives in
  [`samples/ReLib.Samples.ConsoleLauncher`](samples/ReLib.Samples.ConsoleLauncher).
- **Launch tiers** — how Vanilla / LaunchWrapper / ModLauncher invocations are assembled.
- **Extending** — add a new loader by contributing a metadata mapper, never by touching the
  executor (see the `ILaunchTierStrategy` seam).

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Platform support: Windows, Linux, macOS (Minecraft Java Edition).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for build, test, and PR guidelines.

## License

[MIT](LICENSE) © Hoxiee
