# ReLib

[![NuGet](https://img.shields.io/nuget/v/ReLib?label=ReLib)](https://www.nuget.org/packages/ReLib)
[![NuGet Downloads](https://img.shields.io/nuget/dt/ReLib)](https://www.nuget.org/packages/ReLib)
[![License](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](https://github.com/rookstudio/ReLib/blob/main/LICENSE)

A .NET 10 library for resolving, installing, and launching **Minecraft Java Edition** with
support for vanilla and every major mod loader — Forge, NeoForge, Fabric, Quilt, LiteLoader.

ReLib is built as a library, not a launcher: you keep full control of the UI, storage layout,
and authentication while ReLib owns the hard parts (metadata resolution, file installation,
Java runtime management, and process launching).

## Packages

ReLib is one repository with composable packages: reference the facade and only the modules you
need. The implementation assemblies (`ReLib.Engine`, `ReLib.Meta.Resolution`) ship inside the
`ReLib` package and are not separate NuGet identities.

| Package | Purpose |
|---|---|
| `ReLib` | Facade, install pipeline, launch strategies, Java runtime management |
| `ReLib.Meta.Abstractions` | Metadata models, sources, resolution contracts |
| `ReLib.Engine.Abstractions` | Engine-side seams used by custom launchers |
| `ReLib.Auth.Abstractions` | Session/credential contracts shared by auth providers |
| `ReLib.Auth.Microsoft` | Microsoft/Xbox device-code authentication |
| `ReLib.Auth.ElyBy` | Ely.by authentication |
| `ReLib.Auth.Offline` | Offline authenticator for local play |
| `ReLib.Meta.Sources.MetaLauncher` | Prism-compatible meta-launcher source |
| `ReLib.Meta.Sources.Upstream` | Mojang piston-meta source |
| `ReLib.Mods.Abstractions` | Mod-provider contracts and models |
| `ReLib.Mods` | Mod manager, jar metadata and install helpers |
| `ReLib.Mods.Providers.Modrinth` | Modrinth provider |
| `ReLib.Mods.Providers.CurseForge` | CurseForge provider |
| `ReLib.Mods.Import` | Modpack importers (mrpack, MultiMC, CurseForge, Technic) |
| `ReLib.Content` | Content-addressed storage helpers |

## Repository layout

One source tree builds every package and the sample launcher:

```text
src/       ReLib facade, engine, metadata, auth and mod-provider packages
tests/     unit, approval and conformance suites; Modrinth network tests carry Category=Integration
samples/   ConsoleLauncher, the end-to-end composition example
gate.sh    build + test (network tests excluded; they run in the scheduled workflow)
```

The former `ReLib.Auth.*`, `ReLib.Meta.Sources`, `ReLib.Mods*` and `ReLib.Samples` repositories
were folded into this one. Their packages keep the same ids and namespaces; only the checkout
moved here.

## Features

- **Verified Mojang source** — `MojangUpstreamSource` bounds every metadata document, verifies each
  version JSON against the manifest's SHA-1, and maps only shapes a launch plan can actually use;
  `PistonMetaClient` accepts a caller's URL policy so a launcher keeps its own declared hosts.
- **Metadata resolution** — resolves version + loader dependency graphs from pluggable sources
  (meta-launcher meta (ElyPrism fork of PrismLauncher's meta-launcher), Mojang piston-meta) and merges
  them into a single `LaunchProfile`.
- **Parallel installation** — TPL-Dataflow download pipeline with SHA-1 verification, retries,
  atomic renames, and per-file / per-byte progress reporting.
- **Java runtime management** — detects local runtimes (registry, `/usr/lib/jvm`, `JAVA_HOME`,
  `PATH`) and can install missing runtimes from Mojang or Adoptium. `DescribeJavaAsync` exposes a
  pure managed-runtime plan (publisher URLs, digests, exact sizes, confined paths, executable mode,
  and tree recipe) for launchers that apply downloads through their own governed storage layer.
- **Launch tiers** — one strategy per mechanism: plain classpath (vanilla/Fabric/Quilt),
  LaunchWrapper (legacy Forge/LiteLoader), and ModLauncher (modern Forge/NeoForge).
- **Launch description** — `DescribeLaunchAsync` returns the exact `ProcessLaunchConfig` a launch
  would start; `LaunchAsync(config)` starts that config verbatim, so a preview/approval surface and
  the real start cannot diverge. The command-line printer uses the same assembly path.
- **Native selection** — `DescribeNatives` and `InstallPlan.Natives` cover both legacy per-OS
  `natives` maps and modern standalone classifier libraries in both metadata shapes
  (`group:artifact:version:natives-*` and meta-launcher's `group:artifact-natives-*:version`).
  The caller gets the one architecture variant this process can use; native-only entries stay off
  the classpath.
- **Fallback repositories** — `GameFileEntry.FallbackUrls` and `InstallFile.FallbackUrls` carry
  alternate repositories for one target; the installer tries them in order instead of losing them
  to path deduplication.
- **Pluggable auth** — Microsoft (device-code OAuth), Ely.by; offline play via the ReLib.Auth.Offline package + explicit authenticator registration.
- **Secret-safe process output** — the access token (`CensorFilter`) is removed from captured
  stdio, live output lines, and `BuildCommandLine` previews. `ProcessLaunchConfig.OutputProgress`
  streams lines while the game runs; `CaptureOutput = false` keeps a long session out of memory.
- **Installer integrity** — downloads verify the exact declared size as well as the digest,
  hash-less entries are surfaced and can be refused with `InstallOptions.RequireFileHashes`, and
  retry progress no longer counts discarded attempts. A persisted verified-file cache
  (`InstallOptions.VerificationCachePath`) avoids re-hashing unchanged files, interrupted
  downloads resume from a partial with an HTTP range, and retry delays are bounded.
- **Installer processors** — upstream Forge/NeoForge 1.13+ installers are fetched with their
  Maven SHA-1, their `install_profile.json` processors are planned and executed, and the produced
  `PATCHED` client is verified before launch. `InstallPlan.Installer` exposes the same expanded
  processor/data/marker plan to a caller that materialises files through its own effect system.
  The meta-launcher path remains autonomous through ForgeWrapper. A profile that still needs
  installer work reports `LaunchProfile.RequiresInstallerProcessing`.
- **Mod loading** — metadata providers for Modrinth and CurseForge, plus modpack importers
  (mrpack, MultiMC, CurseForge, Technic).
- **Pure pack inspection** — `ModpackInspector` reads mrpack and Prism/MultiMC archives without
  writes or HTTP, returning component roots, remote downloads, exact archive entries and digests
  for a launcher that applies files through its own storage layer. `CurseForgePackInspector` does
  the same for a CurseForge pack through a caller-supplied keyed file resolver.
- **CurseForge file metadata** — `CurseForgeModProvider.GetFileMetadataAsync` returns exact size,
  digests, dependency edges, class id and provenance, so a launcher does not need a second
  CurseForge JSON parser.

## Loader support

ReLib resolves and installs every supported loader from upstream metadata. For modern Forge and
NeoForge the upstream path runs the official installer processors itself; the meta-launcher path
is still available and launches through ForgeWrapper.

| Loader / version | Metadata source | Install | Launch |
|---|---|---|---|
| Vanilla, Fabric, Quilt, LiteLoader | upstream or meta-launcher | ReLib downloads every file | ReLib |
| Forge ≤ 1.12.2 (LaunchWrapper) | upstream or meta-launcher | ReLib | ReLib |
| Forge 1.13+ / NeoForge | upstream Maven | ReLib downloads the installer and libraries, verifies its SHA-1, and executes the `install_profile.json` processors | ReLib after the patched client exists |
| Forge 1.13+ / NeoForge | meta-launcher | ReLib downloads libraries and installer tooling; ForgeWrapper runs the installer at launch | ReLib |

An installer whose metadata is unreadable or whose processors are missing fails with
`MalformedResponseException` instead of being reported as a nonexistent component. The launch
pipeline still refuses a profile that has not produced its patched client unless
`LaunchOptions.AllowPreinstalledLoader` says the official installer already ran elsewhere.
`LaunchProfile.RequiresInstallerProcessing` reports which path a profile needs.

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
using ReLib.Meta.Abstractions.Profiles;
using ReLib.Meta.Abstractions.Sourcing;

// 1. Shared HTTP + meta source (meta-launcher index covers vanilla + loaders)
var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
var source = new ReLib.Meta.Sources.MetaLauncher.MetaLauncherSource(
    new ReLib.Meta.Sources.MetaLauncher.Client.MetaLauncherHttpClient(http));

var client = ReLibClientFactory.Create(new ReLibClientOptions
{
    Meta = new MetaConfig
    {
        Source = source,
        CacheDirectory = "cache/meta",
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

// Paths and per-op knobs are per call — the client holds no baked paths:
var paths = new PathsConfig
{
    GameDirectory = "instances/1.20.4",
    LibrariesDirectory = "libraries",
    NativesDirectory = "instances/1.20.4/natives",
    AssetsDirectory = "assets",
    RuntimeDirectory = "runtime",
};

// 2. Resolve the dependency graph (Minecraft + optional loader) into a LaunchProfile
var roots = new[]
{
    new MetaComponentRef { Uid = WellKnownUids.Minecraft, Version = "1.20.4" },
};
var profile = await client.ResolveAsync(roots);

// 3. Install game files (libraries, assets, natives, client JAR) — paths + per-op
// install knobs are supplied per call, so the caller controls freshness.
await client.InstallAsync(roots, paths,
    new ReLib.Engine.Abstractions.Install.InstallOptions
    {
        MaxConcurrentTasks = 10,
        MaxConcurrentDownloads = 6,
        DownloadRetryCount = 3,
    });

// 4. Resolve a session and build the placeholder context (per-call paths + launch knobs)
var session = await client.ResolveSessionAsync();
var context = await client.BuildContextAsync(profile, session, "1.20.4", paths);

// 5. Launch — waitForExit: false starts the game detached
var result = await client.LaunchAsync(profile, context, paths, waitForExit: false);
Console.WriteLine($"Started: {result.Started}, ExitCode: {result.ExitCode}");
```

## Documentation

- **Launcher pipeline** — `resolve → install → launch` is the reference flow.
  A complete working sample lives in
  [samples/ReLib.Samples.ConsoleLauncher](samples/ReLib.Samples.ConsoleLauncher).
- **Launch tiers** — how Vanilla / LaunchWrapper / ModLauncher invocations are assembled.
- **Extending** — add a new loader by contributing a metadata mapper, never by touching the
  executor (see the `ILaunchTierStrategy` seam).
- **Security** — see [SECURITY.md](SECURITY.md) for the reporting process and the properties this
  library is expected to keep.

## Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Platform support: Windows, Linux, macOS (Minecraft Java Edition).

## Contributing

See [CONTRIBUTING.md](https://github.com/rookstudio/ReLib/blob/main/CONTRIBUTING.md) for build, test, and PR guidelines.

## License

[Apache-2.0](https://github.com/rookstudio/ReLib/blob/main/LICENSE) © Hoxiee

## Legal

ReLib is an independent project with no relationship to the rights holders of the game it launches.

NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.

Minecraft is a trademark of Mojang Synergies AB. Mojang and Microsoft are named here only to
describe the services and endpoints ReLib talks to.
