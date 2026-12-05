# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Test

```bash
# Build all projects
dotnet build

# Build a specific project
dotnet build src/ReLib.Engine/ReLib.Engine.csproj

# Run all tests
dotnet test

# Run a single test class
dotnet test --filter "FullyQualifiedName~PlaceholderResolverTests"

# Run a specific test method
dotnet test --filter "FullyQualifiedName~PlaceholderResolverTests.Resolve_WithValidArguments_ReturnsResolved"

# Run tests in a specific project
dotnet test tests/ReLib.Engine.Tests/ReLib.Engine.Tests.csproj

# Format code
dotnet format

# Clean build artifacts
dotnet clean && dotnet restore
```

Requirements: .NET 10 SDK (see `global.json` for exact version).

## Project Structure

```
ReLib/
├── src/                              # Core libraries
│   ├── ReLib/                        # Client entry point + config + service facades
│   │   ├── ReLibClient.cs            # Public API: resolve → install → launch
│   │   ├── ReLibClientFactory.cs     # Composition root (all defaults live here)
│   │   ├── ReLibClientOptions.cs     # Structural options (fixed at client construction)
│   │   ├── ReLibConfig.cs            # Structural config sections (Meta/Java/Memory/Window/Server/Auth)
│   │   └── Services/                 # InstallService, AuthService (client-level facades)
│   ├── ReLib.Engine.Abstractions/    # Engine contracts: Install/, Java/, Launch/,
│   │   │                            #   Placeholders/, Process/, Traits/
│   ├── ReLib.Engine/                 # Engine implementation
│   │   ├── Launch/                   # LaunchExecutor + tier strategies (strategy pattern)
│   │   │   ├── LaunchExecutor.cs     # Orchestrates launch pipeline (Java → traits → tier)
│   │   │   ├── Tiers/                # VanillaTierStrategy, ModLauncherTierStrategy,
│   │   │   │   │                     #   LaunchTierStrategies (tier → strategy table)
│   │   │   ├── ClasspathBuilder.cs   # classpath/module-path strings
│   │   │   ├── LibraryPathResolver.cs    # Maven path → URL/local-path resolution
│   │   │   └── PathUtils.cs
│   │   ├── Installer/               # Parallel download pipeline (TPL Dataflow)
│   │   │   ├── ParallelGameInstaller.cs  # checker → downloader pipeline + retries
│   │   │   ├── GameFileExtractor.cs      # game/asset/native extraction
│   │   │   └── UpdateTasks/              # post-download processing (ChmodTask)
│   │   ├── Java/                    # Java runtime detection + installation
│   │   │   ├── JavaRuntimeLocator.cs / JavaRuntimeInstaller.cs / JavaRuntimeService.cs
│   │   │   ├── JavaBinaryFinder.cs / ArchiveExtractor.cs / JavaRuntimeManifestResolver.cs
│   │   │   ├── Sources/             # MojangJavaRuntimeSource, AdoptiumJavaRuntimeSource,
│   │   │   │                       #   CompositeJavaRuntimeSource
│   │   │   └── Models/              # Java runtime data models + AdoptiumApiModels
│   │   ├── Placeholders/            # ${...} placeholder expansion
│   │   │   ├── PlaceholderResolver.cs
│   │   │   ├── ContextBuilder.cs    # Builds PlaceholderContext from profile+config
│   │   │   └── LegacyOptionsTxt.cs
│   │   ├── Process/                 # Process execution
│   │   │   ├── ProcessLauncher.cs   # Java process launch
│   │   │   └── Shell/               # SystemShellRunner (pre/post commands)
│   │   └── Traits/                  # TraitApplier (meta-launcher +trait handlers)
│   ├── ReLib.Meta.Abstractions/      # Core domain models
│   │   ├── Components/              # MetaComponent, LaunchFragment, LaunchTier,
│   │   │   │                       #   ComponentKind, MetaRequirement, RuledArgument, LoaderType
│   │   ├── Profiles/                # LaunchProfile, AssetEntry, JavaRequirement, PathsConfig
│   │   ├── Libraries/               # LibraryEntry, NativeLibrarySpec
│   │   ├── Evaluation/              # RulesEvaluator, EvaluationContext
│   │   ├── Sourcing/                # IMetaSource, MetaComponentRef
│   │   └── Versioning/              # SchemaVersion
│   ├── ReLib.Meta.Resolution/        # Dependency graph + merging
│   │   ├── Graph/                   # DependencyGraphResolver (BFS requires/recommends)
│   │   ├── Merging/                 # ProfileMerger, LibraryDeduplicator, ArgumentMerger
│   │   └── SourceAggregation/       # CompositeMetaSource, CachingMetaSource
│   ├── ReLib.Auth.Abstractions/      # AuthSession + IAuthenticator + exceptions
│   └── ReLib.Auth.Offline/           # OfflineAuthenticator
├── tests/                           # xUnit test projects (one per src project)
│   ├── ReLib.TestKit/               # Builders (MetaComponentBuilder, ...) + InMemoryMetaSource
│   ├── ReLib.Tests/  ReLib.ApprovalTests/  ReLib.Engine.Tests/
│   ├── ReLib.Meta.Abstractions.Tests/  ReLib.Meta.Resolution.Tests/
│   └── ReLib.Auth.Abstractions.Tests/   ReLib.Auth.Offline.Tests/
├── Directory.Packages.props         # Central package version management
├── Directory.Build.props            # Common build properties (net10.0, nullable, etc.)
├── global.json                      # .NET SDK version
└── ReLib.slnx                       # Solution file (new .slnx format)

# Additional packages in this repository
- auth providers: src/ReLib.Auth.Microsoft, src/ReLib.Auth.ElyBy
- metadata sources: src/ReLib.Meta.Sources.MetaLauncher, src/ReLib.Meta.Sources.Upstream
- mods: src/ReLib.Mods, src/ReLib.Mods.Import, src/ReLib.Mods.Providers.Modrinth, src/ReLib.Mods.Providers.CurseForge
- reference consumer: samples/ReLib.Samples.ConsoleLauncher
```

## Architecture Overview

### Data Flow
```
IMetaSource → DependencyGraphResolver (BFS) → List<MetaComponent>
    → ProfileMerger (merge by Order) → LaunchProfile
    → LaunchExecutor (resolve placeholders → apply traits → dispatch tier strategy)
    → ProcessLauncher → Java process
```

### Key Design Patterns

- **Strategy Pattern via LaunchTier**: Each launch mechanism (Vanilla, LaunchWrapper, ModLauncher) gets its own `ILaunchTierStrategy`. The executor dispatches on `LaunchProfile.Tier` — no loader-specific if/switch in the executor. A new loader = a new strategy, not edits to existing code.

- **IMetaSource + CompositeMetaSource**: Metadata sources are pluggable. `CompositeMetaSource` chains them (first non-null wins). Sources: `MetaLauncherSource` (meta-launcher metadata), `MojangUpstreamSource` (vanilla piston meta).

- **ProfileMerger Merging Rules**:
  - MainClass: last non-null wins (highest `Order`)
  - Tier: highest-order component that declares one
  - Libraries: deduplicated by group:artifact
  - Arguments: concatenated via `ArgumentMerger`
  - Traits: unified set
  - AssetIndex, JavaRequirement: from lowest-order component (the game)
  - Standard JVM args with `${placeholders}` added during merge

- **Placeholder Resolver**: Expands `${name}` tokens in argument strings. Resolution order: extraPlaceholders > canonical name > aliases → left as-is. Canonical names read from `PlaceholderContext`.

- **Dependency Resolution**: BFS over requires (hard), recommends (soft, configurable), and AutoResolve (source-suggested). Conflict detection for `equals` requirements (same uid, different exact versions).

- **Two-stage Parallel Installer**: TPL Dataflow pipeline — checker (SHA-1 + file existence) → downloader (HTTP + SHA-1 verify + atomic rename + post-tasks). Retries with configurable concurrency.

### Launch Tiers

| Tier | Mechanism | Loaders | Main Class |
|------|-----------|---------|------------|
| Vanilla | Plain classpath (-cp) | Vanilla MC, Fabric, Quilt | profile's main class |
| LaunchWrapper | -cp with --tweakClass | Legacy Forge, LiteLoader | net.minecraft.launchwrapper.Launch |
| ModLauncher | Module path + ForgeWrapper | Modern Forge/NeoForge | ForgeWrapper Main |

## NuGet Dependencies

Centrally managed in `Directory.Packages.props`:
- **DI**: Microsoft.Extensions.DependencyInjection
- **Logging**: Microsoft.Extensions.Logging.Abstractions
- **Testing**: xUnit, FluentAssertions, NSubstitute, Test SDK, coverlet
- No external DI container — manual DI in `ReLibClient` constructor

## Important Conventions

- **Nullable enabled** everywhere, **TreatWarningsAsErrors** on
- **LangVersion 13** (C# 13), **ImplicitUsings** enabled
- **Record types** for domain models (`sealed record` for DTOs like `MetaComponent`, `LaunchProfile`, `LibraryEntry`)
- **Central package management** — add new dependencies to `Directory.Packages.props`, reference them without version in `.csproj`
- **`.slnx`** solution format (new XML-based format, not the old `.sln`)
- All projects target **net10.0**
- **DocumentationFile** generated, and **CS1591 (missing XML docs) is an error for packable (library) projects** — the shipped public API must be documented. Test and sample projects (non-packable) re-suppress it via `Directory.Build.targets`.
- **MinVer** for versioning with `preview` pre-release phase
