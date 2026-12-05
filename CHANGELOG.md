# Changelog

All notable changes to this project are documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).
Release notes are auto-generated from PRs and mirrored here.

## [Unreleased]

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
