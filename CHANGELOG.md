# Changelog

All notable changes to this project are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).
Release notes are auto-generated from PRs and mirrored here.

## [Unreleased]

- **Security/process:** access tokens are now censored from the debug-log command line and from
  every `BuildCommandLine` preview, not only from captured stdio. `ProcessLaunchConfig.Censor`
  exposes the same replacement for custom launchers. The default launcher also streams stdout and
  stderr line by line through `OutputProgress` while the process runs, and `CaptureOutput = false`
  drains the pipes without retaining the whole session in memory.
- **Security/filesystem:** `SafePath` now resolves existing symbolic links under the extraction
  root and refuses a link whose real target leaves it; the lexical traversal check remains. This
  closes writes through a pre-created link inside a Java runtime or asset directory.
- **Engine/install:** downloads verify the declared byte size even when no digest is published;
  hash-less cache entries are repaired when their size differs; `InstallOptions.RequireFileHashes`
  refuses unverified entries. Byte progress is aggregated with atomic counters instead of a
  `ThreadLocal`, a retry discards its attempt's bytes, and a faulted downloader unblocks the
  bounded feed instead of leaving `InstallAsync` waiting for capacity.
- **Metadata/install:** upstream Forge/NeoForge 1.13+ installers now install end-to-end. ReLib
  reads `version.json` and `install_profile.json` from the installer (ranged read with full
  download fallback), fetches the installer only after verifying its Maven SHA-1, maps the
  declared libraries and processors, and runs the official processor chain to produce and verify
  the patched client. The JARs map to `InstallerProfile`/`InstallerProcessor` on
  `LaunchFragment`; `InstallAsync` resolves Java, runs the processors after downloads and before
  native extraction, and an idempotence marker prevents a second run. `LaunchProfile.RequiresInstallerProcessing` still reports profiles that need installer work; the launch guard
  now accepts one once its patched client exists. Unreadable installer metadata and missing
  processors surface as `MalformedResponseException` instead of `ComponentNotFoundException`.
  The on-disk metadata cache generation was bumped for the new field.
- **Engine/install:** `InstallOptions.DownloadReadTimeout` bounds how long a download may go
  without receiving a byte and retries a stalled attempt. `HttpClient.Timeout` stops at the
  response headers while the body is streamed, so a CDN that accepts a connection and then stops
  writing previously hung `InstallAsync` indefinitely. Interrupted downloads resume with an HTTP
  range from a stable partial file, and retryable attempts use a bounded linear backoff.
- **Engine/install:** `InstallOptions.VerificationCachePath` enables a persisted verified-file
  cache keyed by path, digest, algorithm, exact size and last-write time; `InstallService`
  defaults it to `<gameDir>/.relib/verified-files.json`, while a direct installer call without a
  path remains cacheless. Cache hits avoid re-opening and re-hashing unchanged files; malformed
  or unwritable caches fall back to hashing and never fail an install.
- **Metadata/install:** `InstallPlan.Installer` now exposes the expanded official installer plan
  for upstream Forge/NeoForge: processor steps, main class when the JAR is already present,
  classpath, arguments, declared outputs, data extraction entries, marker and patched-client
  paths. The processor completion marker now validates every declared output and staged data
  file, not only `PATCHED`, so a partial deletion cannot be hidden by a stale marker.
- **Launch options:** `LaunchOptionsBuilder.Window(..., fullscreen: false)` clears an earlier
  fullscreen setting; `QuickPlayServer` no longer appends a second port to an address that already
  contains one.
- **Mods/CurseForge:** `CurseForgeModProvider` now exposes `CurseForgeFileMetadata` through
  `GetFileMetadataAsync`/`GetFileMetadataListAsync`: exact size, SHA-1/SHA-256, dependency edges,
  the owning project's class id and provenance. The API key can be supplied per API request without
  mutating a shared client. `CurseForgePackInspector` reads a CurseForge pack through an
  `ICurseForgeFileResolver`, places each file by class id, and stages the manifest's override root
  with the same archive guards as the other formats.
- **Metadata/Mojang:** `MojangUpstreamSource` now verifies each version JSON against the SHA-1 its
  manifest published, bounds every metadata document before parsing, recommends the release channel
  rather than only the latest release, and refuses a version with no main class, a library with no
  Maven coordinate, or a rule with no action next to the malformed field. `PistonMetaClient` applies
  a caller-supplied URL policy (for example a launcher's declared-host check) and exposes the exact
  bytes through `IPistonMetaClient.GetVersionBytesAsync`.
- **Mods/import:** added `ModpackInspector`, a pure inspection facade that reads mrpack and
  Prism/MultiMC archives without an HTTP client or writes. `ModpackInspection` overrides now name
  the exact `ArchiveEntry`, hashes carry SHA-256, and mrpack `client-overrides/` are honored with
  the format's precedence. Prism inspection maps `mmc-pack.json` components to roots and stages
  every game-directory file as a digest-addressed override. Pack limits now match the launcher's
  governed storage bounds (8,192 entries, 256 MiB per entry, 1 GiB total) and downloads must be
  HTTPS.
- **Engine:** `GameFileEntry`/`InstallFile` now carry `FallbackUrls`; alternate Maven
  repositories are tried after the primary instead of being silently dropped by path
  deduplication. `DownloadRetryCount = 0` means exactly one attempt. Download and metadata-cache
  temp files are unique per write, so concurrent launchers cannot truncate each other.
- **Engine:** standalone native selection now uses the real classifier vocabulary
  (`natives-macos-arm64`) and both metadata shapes (upstream four-part and meta-launcher
  `artifact-natives-*`). Exactly one architecture variant is selected, native-only entries stay
  off the classpath, and module-path libraries are included in the install plan.
- **Engine/security:** Maven coordinates, asset keys, asset index ids, Java runtime file names and
  Adoptium package names are confined before they reach the filesystem; malformed asset hashes are
  rejected instead of becoming path segments.
- **Metadata:** meta-launcher no longer drops same-coordinate jar+natives pairs; LiteLoader
  repository URLs are treated as Maven bases; 404 components return null; root-order-independent
  requirement matching and root/requirement version conflicts are enforced. Parse failures in
  upstream loader indexes/components are typed `MalformedResponseException` so stale-cache fallback
  can apply.
- **Mods/import:** mrpack files marked `env.client = unsupported` are skipped, the manifest is read
  through a bounded buffer, downloaded files are verified against declared hashes/sizes, and archive
  extraction enforces size/ratio limits with atomic writes. MultiMC canonical loader uids and
  CurseForge custom override roots are honored. Modrinth search no longer advertises a version
  number as a file id; CurseForge MD5 is not exposed as SHA-256.
- **Providers:** the configured User-Agent is applied per request when the caller's HttpClient
  has none; provider construction no longer mutates shared client default headers. Session
  resolution now tries silent → refresh → interactive before reporting failure.
- **Import/API:** archive extraction rejects symlink and special-file entries. The historical
  three-argument `ExtractOverrides` signature is preserved as an overload, and new
  `IGameFileExtractor`/`ILaunchExecutor` members have default implementations that fail explicitly
  instead of breaking older third-party implementers at type load.
- **Content/auth:** content downloads use response-header streaming, cache hits are hash-verified
  and repaired, `ContentCache`/`ContentInstaller` dispose owned clients, and paths tolerate
  trailing separators. Optional Ely.by skin failures and HTTP timeouts no longer fail authentication;
  malformed profiles without a game UUID are rejected.
- Hardened archive extraction against path traversal and made Java extraction cancellation-aware.
- Aligned native-library paths and ReLib.Content package versioning with the shared contract.
- Added strict typed authentication failures for cache-only and refresh-only modes.
- Folded the per-package repositories into this monorepo; package ids and namespaces are unchanged.
- **Auth:** enforced strict Silent/Refresh/Interactive semantics, added the OAuth refresh-token
  grant, deterministic device-code polling tests, and deterministic disposal of every HTTP
  response.
- **Mods:** explicit loader filtering now returns no artifact instead of falling back to an
  incompatible version; local JAR installation is atomic and cancellation-safe.
- **Modpack import:** removed CurseForge CDN URL guessing in favour of typed manual-resolution
  failures; added hermetic CurseForge/Technic tests covering ZipSlip and cleanup.
- **Providers:** documented secure CurseForge API-key configuration and official download URL
  policy; added Modrinth public API approvals and SourceLink-ready package metadata.
- **Sample:** documented the .NET 10 prerequisites, offline defaults, help and print-only smoke
  path.

### Changed

- **Public API hardened (pre-1.0):**
  - Removed the duplicate `IReLibClient` facade interface — `ReLibClient` is the single contract, returned by `ReLibClientFactory.Create`.
  - `BuildContextAsync` no longer performs authentication as a side effect. Use the new `ResolveSessionAsync()` first, then `BuildContextAsync(profile, session, version)`.
  - `ProcessResult` gained `Started` and `Successful` flags; detached launches now report launch success rather than an unobserved exit code.
  - New `WellKnownUids.Minecraft` constant replaces the hard-coded `"net.minecraft"` literal.
- **API freeze:** the `ReLib` facade surface is now locked by an approval test (`tests/ReLib.ApprovalTests`); regenerated via `UPDATE_API_APPROVALS=1`.
- **XML docs enforced:** `CS1591` is now an error for library projects; ~440 doc comments added across all packages.

### Added

- OSS foundation: `LICENSE` (MIT), `README`, and `CONTRIBUTING` (build, test, API-freeze and
  contribution-provenance rules).
- CI (`build` + `test` + `format` gate) and tag-gated NuGet release workflow with GitHub Releases.
- NuGet package metadata (readme, license expression, repository URL) on all packable projects.
- Sample launcher: new `--source upstream` mode composes Mojang piston-meta with all upstream loader APIs (Fabric, Quilt, Forge, NeoForge, LiteLoader) for real-metadata testing, plus clean typed error reporting (`ComponentNotFound` / `MetaSource` / cancellation instead of raw stack traces).

### Fixed

- Multi-root `InstallAsync` no longer silently falls back to an arbitrary root when `net.minecraft` is absent — it throws `ArgumentException`.
- Javadoc `{@code ...}` syntax in XML docs replaced with proper `<see langword="..."/>`.
- **Robustness (found by real-metadata testing):**
  - `CompositeMetaSource` now skips a failing source and continues to the next one; the failure is surfaced only when *every* source fails. Previously one flaky provider (e.g. the large NeoForge Maven index timing out) took down the whole resolution.
  - `DependencyGraphResolver` now throws `ComponentNotFoundException` for a root the source cannot provide, instead of silently producing a "vanilla-only" profile for a requested loader.
  - `UpstreamLoaderSource` wraps network failures in `MetaSourceUnavailableException` (timeouts no longer leak as raw `TaskCanceledException`).
  - LiteLoader manifest DTO rewritten to match the real `dl.liteloader.com` structure (stream-level shared libraries + per-build entries); the snapshot/artefact streams parse correctly now.
