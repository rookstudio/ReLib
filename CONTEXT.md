# ReLib Domain Glossary

Living vocabulary for the ReLib codebase. Kept current by architecture reviews — when a
deepened module gets a name, it lands here so future reviews speak the same language.

## Core domain

- **Meta component** — a single piece of launch metadata (game, loader, library) produced by
  a meta source; canonical form is `MetaComponent`.
- **Meta source** — a provider of meta components behind the `IMetaSource` seam. Examples:
  meta-launcher meta, Mojang piston meta, the upstream loader source.
- **Upstream loader source** — the single `IMetaSource` for every upstream loader (Fabric,
  Quilt, Forge, NeoForge). A loader is pure data (`LoaderData`): uid, name template, order,
  index URLs, profile-id prefix, recommendation rule. The source provides two shapes: the
  **knot shape** (game-versions index + profile JSON per loader) and the **maven shape**
  (Maven metadata index + version.json extracted from the installer JAR). LiteLoader keeps a
  bespoke litemod shape. Adding a loader = adding data, never a class.
- **Launch tier rules** — the single home for tier classification from a main class
  (`LaunchTierRules`); every loader shape derives its tier from it.
- **Launch profile** — the merged output of resolving meta components (`LaunchProfile`);
  the input every downstream module consumes.
- **MetaLauncher index** — `MetaLauncherSource.GetIndexAsync` returns the real index: the union of
  the per-uid `index.json` files for the well-known uids (game, loaders, Java runtimes,
  LWJGL), cached per uid with 404s cached as absent. The dead `IVersionProvider`
  abstraction is gone, and the graph resolver dropped its hardcoded empty-index quirk:
  requirement matching is index-driven everywhere, with no source-specific special cases.
- **Placeholder context** — a pure value (`PlaceholderContext`) describing one launch
  session: player, version, game paths, runtime. Built by the context builder, consumed by
  the launch module. It is an input, never a module that mutates it.

## Launch

- **Launch module** — the deep module that owns the whole launch story: Java resolution
  (ensure + locate as one path), placeholder expansion, tier dispatch, and process start,
  plus pre/post shell hooks. Exposes two narrow calls: launch and build-command-line.
  Both calls run the same pipeline; the printed form is the same invocation with the
  configured censor filter applied, so a token never reaches a log or a preview.
- **Java step** — one implementation of "make a Java runtime available": explicit path →
  ensure (install if a runtime is required and an installer is configured) → locate →
  typed exception. Single failure semantics, shared by launch and install.
- **Late-bound placeholder** — `${classpath}`, `${module_path}`, `${classpath_separator}`:
  intentionally not resolved by the placeholder resolver; the launch module substitutes
  them in one final pass with the tier's computed paths. One mechanism, one home.
- **Tier registry** — the seam mapping a launch tier to its strategy behavior. A real seam:
  injectable through configuration, defaults assembled in the composition root.

## Mods

- **Provider core** — the shared plumbing behind the `IModProvider` seam: retry (API calls
  and downloads), search cache, version filtering. Adapters contribute only endpoints and
  JSON mapping.
- **Version candidate** — the neutral version DTO (`ModVersionCandidate`) providers emit
  for one downloadable file: id, display name, file name, download URL, hashes, game
  versions, loaders, published date. Providers parse their own formats; everything after
  (filtering, selection) is shared.
- **Download owner** — the caller of `OpenDownloadStreamAsync` owns the returned stream;
  the provider core never disposes a response whose stream it handed out.
- **Metadata format row** — one entry of the JAR metadata dispatch table: the zip entries
  a format claims plus its parser. The zip core probes rows in priority order; the first
  format that yields metadata wins. New format = one table row, the core never changes.
- **Zip core** — the shared jar plumbing: open → probe → parse, plus the
  entry→text/text→JSON helpers (`JarEntryReader`) all format parsers build on. Parsers
  receive text, never open zip entries themselves.
- **Pack extraction core** — the shared module behind modpack importers: download with
  retry (single URL or mirrors), zip-slip-guarded override/content-directory extraction,
  slugify, hashing. Importers parse one manifest format each and declare it — the
  composite dispatches on the declared format, never on a type-switch.
- **Declared format** — `IModpackImporter.Format`: the pack format an importer handles.
  Detection stays in `ImportDetector`; dispatch goes straight to the importer that
  declares the detected format. New importer = new parser, composite never changes.

## Platform

- **Platform module** — the single home for platform facts and rules
  (`Platform` in `ReLib.Meta.Abstractions`): current OS name and architecture following
  Mojang conventions (`linux`, `windows`, `osx`, `osx-arm64`), `IsArmMac`, and the shared
  `OsNameMatches` rule. Four call sites used to re-derive the OS — the Java runtime
  manifest resolver returned `osx` on every Mac, so Mojang runtimes picked the Intel build
  on Apple Silicon. Every consumer reads from here; the resolver fixes itself by reading.
