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
│   ├── ReLib/                        # Client entry point + config
│   │   ├── ReLibClient.cs            # Public API: resolve → install → launch
│   │   └── ReLibConfig.cs            # All configurable options
│   ├── ReLib.Engine/                 # Launch execution, installation
│   │   ├── ILaunchExecutor.cs        # Orchestrates launch pipeline
│   │   ├── EngineEndpoints.cs        # Shared constants (asset URL, Java manifest URL)
│   │   ├── Launch/                   # Tier strategies (strategy pattern)
│   │   │   ├── Tiers/
│   │   │   │   ├── VanillaTierStrategy.cs
│   │   │   │   ├── LaunchWrapperTierStrategy.cs   (legacy Forge)
│   │   │   │   ├── ModLauncherTierStrategy.cs      (modern Forge/NeoForge)
│   │   │   │   └── LaunchTierStrategies.cs         # Strategy selector
│   │   │   ├── ClasspathBuilder.cs
│   │   │   ├── ContextBuilder.cs     # Builds PlaceholderContext from profile+config
│   │   │   ├── ILaunchTierStrategy.cs
│   │   │   ├── LibraryPathResolver.cs    # Maven path → URL/local-path resolution
│   │   │   └── PathUtils.cs
│   │   ├── Installer/               # Parallel download pipeline (TPL Dataflow)
│   │   │   ├── ParallelGameInstaller.cs
│   │   │   ├── GameFileExtractor.cs
│   │   │   ├── GameFileEntry.cs
│   │   │   ├── IGameInstaller.cs
│   │   │   ├── FileProgress.cs / InstallProgress.cs    # Progress reporting
│   │   │   └── UpdateTasks/                            # Post-download processing
│   │   │       ├── IUpdateTask.cs
│   │   │       └── ChmodTask.cs
│   │   ├── Java/                    # Java runtime detection + installation
│   │   │   ├── IJavaRuntimeLocator.cs / IJavaRuntimeInstaller.cs
│   │   │   ├── JavaRuntimeLocator.cs / JavaRuntimeInstaller.cs
│   │   │   ├── JavaBinaryFinder.cs / ArchiveExtractor.cs / JavaRuntimeManifestResolver.cs
│   │   │   ├── Sources/             # Runtime source providers
│   │   │   │   ├── IJavaRuntimeSource.cs
│   │   │   │   ├── AdoptiumJavaRuntimeSource.cs
│   │   │   │   ├── CompositeJavaRuntimeSource.cs
│   │   │   │   └── MojangJavaRuntimeSource.cs
│   │   │   └── Models/              # Java runtime data models
│   │   │       ├── JavaRuntimeInfo.cs / JavaFileEntry.cs / JavaManifestEntry.cs
│   │   │       └── AdoptiumApiModels.cs
│   │   ├── Placeholders/            # ${...} placeholder expansion
│   │   │   ├── PlaceholderResolver.cs
│   │   │   └── PlaceholderContext.cs
│   │   ├── Process/                 # Process execution
│   │   │   ├── IProcessLauncher.cs / ProcessLauncher.cs   # Java process launch
│   │   │   └── Shell/               # Shell command runner (pre/post commands)
│   │   │       ├── IShellCommandRunner.cs
│   │   │       └── SystemShellRunner.cs
│   │   └── Traits/                  # meta-launcher +trait handlers
│   │       ├── ITraitHandler.cs
│   │       └── TraitApplier.cs
│   ├── ReLib.Meta.Abstractions/      # Core domain models
│   │   ├── Components/
│   │   │   ├── MetaComponent.cs      # Canonical metadata component
│   │   │   ├── LaunchFragment.cs     # Launch contribution of one component
│   │   │   ├── LaunchTier.cs         # Enum: Vanilla/LaunchWrapper/ModLauncher
│   │   │   ├── ComponentKind.cs
│   │   │   └── MetaRequirement.cs
│   │   ├── Profiles/
│   │   │   └── LaunchProfile.cs      # Final merged profile (output of merging)
│   │   ├── Libraries/
│   │   │   └── LibraryEntry.cs
│   │   └── Sourcing/
│   │       └── IMetaSource.cs        # Interface for metadata providers
│   ├── ReLib.Meta.Resolution/        # Dependency graph + merging
│   │   ├── Graph/
│   │   │   ├── DependencyGraphResolver.cs  # BFS resolution of requires/recommends
│   │   │   └── Internal/RequirementMatcher.cs
│   │   ├── Merging/
│   │   │   ├── ProfileMerger.cs      # Merge components → LaunchProfile
│   │   │   ├── LibraryDeduplicator.cs
│   │   │   └── Internal/ArgumentMerger.cs
│   │   └── SourceAggregation/
│   │       ├── CompositeMetaSource.cs  # Chain multiple IMetaSources
│   │       └── CachingMetaSource.cs
│   └── ReLib.Auth.Abstractions/      # Auth session + IAuthenticator interface
├── auth/                            # Authentication implementations
│   ├── ReLib.Auth.Microsoft/        # Microsoft OAuth (device code flow)
│   └── ReLib.Auth.ElyBy/           # ElyBy auth
├── sources/                         # Metadata source implementations
│   ├── ReLib.Meta.Sources.MetaLauncher/  # meta-launcher meta-repository format
│   ├── ReLib.Meta.Sources.Upstream/ # Mojang piston meta (vanilla only)
├── tests/                           # xUnit test projects
│   ├── ReLib.TestKit/              # Shared test utilities
│   │   ├── Builders/
│   │   │   ├── MetaComponentBuilder.cs  # Fluent builder for tests
│   │   │   └── LaunchProfileBuilder.cs
│   │   └── Fakes/
│   │       └── InMemoryMetaSource.cs
│   └── ReLib.Engine.Tests/
│       ├── PlaceholderResolverTests.cs
│       ├── ProcessLauncherTests.cs
│       └── PathUtilsTests.cs
├── samples/                         # Sample applications
│   └── ReLib.Samples.ConsoleLauncher/ # Reference launcher example
│       ├── Program.cs                 # Entry: parse CLI → run pipeline
│       ├── Cli/
│       │   ├── CliOptions.cs          # Strongly typed CLI options
│       │   └── CliParser.cs           # Parse args + --help
│       └── Launcher/
│           ├── ReLibSetup.cs          # ReLibClient factory (REFERENCE)
│           ├── LaunchPipeline.cs      # resolve → install → launch
│           └── Sources/
│               ├── SourceFactory.cs   # IMetaSource factory by name
│               └── LocalMetaSource.cs # Offline meta-launcher JSON source
├── libraries/.cache/meta/           # Cached metadata JSON files
├── Directory.Packages.props         # Central package version management
├── Directory.Build.props            # Common build properties (net10.0, nullable, etc.)
├── global.json                      # .NET SDK version
└── ReLib.slnx                       # Solution file (new .slnx format)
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
