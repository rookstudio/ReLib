# Contributing to ReLib

Thanks for wanting to help. ReLib is a **library**, not a launcher: everything here is judged by
whether a launcher author can depend on it without surprises. That shapes most of the rules below.

This file covers what is specific to ReLib.

## Getting set up

```bash
git clone https://github.com/rookstudio/ReLib.git
cd ReLib
./gate.sh
```

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). `global.json` pins
`10.0.100` with `rollForward: latestFeature`, so any 10.0.1xx SDK works.

ReLib is **net10.0-only** and stays that way — that is a deliberate choice, not an oversight.
Please do not send multi-targeting PRs.

## The three gates

CI runs the same three checks through one script: build, format, and tests (excluding the
network-dependent Modrinth cases, which have a scheduled workflow). Reproduce them locally with:

```bash
./gate.sh                            # the authority: all three checks
dotnet build ReLib.slnx              # build only — must be warning-free
dotnet format ReLib.slnx --verify-no-changes   # format only — must print nothing
dotnet test ReLib.slnx --filter "Category!=Integration" -m:1  # tests only
```

**Gate 1 is stricter than it looks.** `Directory.Build.props` sets `TreatWarningsAsErrors=true`,
so there is no such thing as a warning here: an analyzer that fires fails the build. Missing XML
docs on a public member (`CS1591`) also fail the build for every packable project.

If a rule fires on code you believe is correct, the fix is *not* a bare `#pragma`. Either:

- change the code, or
- turn the rule off in `.editorconfig` **with a comment saying why**, next to the others.

`.editorconfig` is a written policy, not a pile of switches. Every rule that is off is off for a
stated domain reason — that URLs are protocol payload paired with a SHA-1 and so stay `string`,
that `ITraitHandler` genuinely wants `List<string>` accumulators, and so on. Add to that argument
rather than working around it. Rules that are *on* are on because they caught real bugs:
culture-dependent formatting in JVM arguments, a leaked `ThreadLocal`, blocking I/O on the
extraction hot path.

One rule is enforced by hand rather than by an analyzer: **no `catch` in ReLib may swallow
`OperationCanceledException`.** A user who cancels a download or closes a sign-in window must get
cancellation, not a generic failure. If you write a broad `catch`, exclude cancellation from it.

## The public API is frozen by a test

`tests/ReLib.ApprovalTests` snapshots the full public surface of every shipped assembly with
[PublicApiGenerator](https://github.com/PublicApiGenerator/PublicApiGenerator) and compares it
against `tests/ReLib.ApprovalTests/ApprovedApi/*.txt`. Any public change — a new member, a renamed
parameter, a reordered optional argument — fails that test.

That is the point. When the change is intended, regenerate and commit the snapshot:

```bash
UPDATE_API_APPROVALS=1 dotnet test tests/ReLib.ApprovalTests
dotnet build ReLib.slnx    # the approved files are copied to the output dir; rebuild before re-running
dotnet test tests/ReLib.ApprovalTests
```

A PR that touches `ApprovedApi/` is a PR that changes the API. Say so in the description and say
what breaks for callers — pre-1.0 we can still change things, but never silently.

## Layout

| Path | What lives there |
| --- | --- |
| `src/ReLib` | The facade: `ReLibClient`, `ReLibClientFactory`, config records. The only entry point most callers see. |
| `src/ReLib.Meta.Abstractions` | Metadata model — components, libraries, rules, profiles. No I/O. |
| `src/ReLib.Meta.Resolution` | Dependency graph resolution, component merging, library dedup. |
| `src/ReLib.Engine.Abstractions` | Contracts the engine is built from: installers, Java location, process launching, placeholders, launch tiers. |
| `src/ReLib.Engine` | The implementations — download pipeline, asset layouts, Java discovery, launch tiers, process launching. |
| `src/ReLib.Auth.Abstractions` | `IAuthenticator`, `AuthSession`, auth exceptions. |
| `src/ReLib.Auth.Offline` | Offline sessions. Never a silent fallback — a caller must register it. |
| `src/ReLib.Content` | Content cache and installer. |
| `tests/ReLib.TestKit` | Shared fakes and builders. Reach for these before writing a new fake. |

Metadata sources (meta-launcher, Mojang piston-meta, loader APIs), the Microsoft and Ely.by
authenticators, the mod/modpack packages, and the console sample all live in this repository under
`src/` and `samples/`.

## Adding loader support

**Contribute a metadata mapper, not an executor branch.** A loader is described by the metadata it
produces: a main class, some libraries, some JVM and game arguments, maybe a launch tier. Map it
into `MetaComponent` and the existing pipeline launches it.

If a loader genuinely needs a new launch *mechanism*, implement `ILaunchTierStrategy` and register
it. `LaunchExecutor` should not learn the name of a single loader — that seam exists so it never
has to.

## Tests

xUnit, FluentAssertions, NSubstitute. A few things that are load-bearing here:

- **No network in tests.** Metadata comes from `InMemoryMetaSource` and fixtures; setting
  `context.Runtime.JavaPath` short-circuits Java discovery. If a test needs the internet, it is
  testing the wrong thing.
- **Golden command-line tests** (`tests/ReLib.Tests/GoldenCommandLineTests.cs`) pin the exact
  argv ReLib produces. Changing one means changing what the game is invoked with — expect the
  diff to be reviewed closely.
- Test names are sentences, not identifiers. `CA1707` is off for tests on purpose.
- FluentAssertions is pinned to **7.x deliberately**: version 8 moved to a commercial license.
  Please do not bump it.

## Versioning and changelog

Versions come from git tags via [MinVer](https://github.com/adamralph/MinVer) — tags are `v`-prefixed
(`v0.2.0`). Do not hand-edit a version into a `.csproj`.

Add an entry under `## [Unreleased]` in `CHANGELOG.md` for anything a consumer would notice:
API changes, behaviour changes, fixes. Follow [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)
and describe the effect on callers, not the shape of the patch.

## Code that must not be contributed

ReLib talks to services and file formats that other launchers also implement. Reimplementing a
documented protocol from observed behaviour is fine and is how most of this library was written.
Copying is not:

- **Do not copy source from another launcher** — not from GPL/AGPL projects, not from
  source-available-but-not-open ones, not as a "translated" port. If you learned the protocol by
  reading someone else's code, write ReLib's version from the protocol, and say in the PR where
  the understanding came from.
- **Do not copy curated data.** Hand-maintained tables — library patch lists, legacy version
  overrides, per-version quirk databases — are the maintainers' work product even when the format
  is trivial. Derive them from upstream metadata or contribute them from scratch.
- **Respect distribution opt-outs.** When a mod host says a file may not be redistributed
  (CurseForge's `allowModDistribution: false`, for instance), ReLib surfaces that to the user. It
  does not guess at CDN URLs to work around it.

By opening a pull request you confirm the code is yours to contribute under the
[Apache-2.0 license](LICENSE).

## Reporting problems

- **Bugs and feature requests** — open an issue. For a launch failure, include the Minecraft
  version, the loader and its version, the OS, and the full command line ReLib produced
  (`BuildCommandLineAsync`), with the access token redacted.
- **Security issues** — do not open a public issue. Use GitHub's private vulnerability reporting
  on this repository (**Security → Report a vulnerability**).
