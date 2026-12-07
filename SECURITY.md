# Security policy

ReLib is a library, but it handles credentials and writes files chosen by remote metadata. A
vulnerability here reaches every launcher that embeds it.

## Reporting

Do not open a public issue. Use GitHub's private vulnerability reporting on this repository
(**Security → Report a vulnerability**). Include the affected package and version, a minimal
reproduction, and the impact you believe it has. We will acknowledge the report, confirm or refute
it, and coordinate a fix and disclosure with you.

## Supported versions

The project is pre-1.0. Security fixes land on `main` and are published from a `v*` tag; only the
latest published version is supported.

## What is in scope

- Credential exposure in logs, captured process output, command-line previews, or exceptions.
- Path traversal or escape from an install/extraction root, including through symbolic links.
- Archive extraction limits (entry count, entry size, compression ratio) and unsafe entry types.
- Verification bypasses: accepting bytes whose published digest or declared size they do not
  match, or serving an unverified cache entry as verified.
- Unsafe process invocation: argument splitting, shell interpretation, or a launch that runs a
  different command than the one described.

## What is not in scope

- A launcher's own storage, approval, or process-supervision layer.
- Malicious metadata that is faithfully rejected but still causes a visible error.
- Minecraft itself, Mojang services, or third-party mod hosts.

## Practices in this repository

- Access tokens are added to `CensorFilter`; the built-in launcher applies it to captured stdio,
  live output lines, and `BuildCommandLine` previews.
- Untrusted archive paths pass through `SafePath`, which resolves existing symbolic links and
  refuses a target outside the root's real location.
- Downloads verify the declared digest and exact size; `InstallOptions.RequireFileHashes` refuses
  hash-less entries when a caller treats integrity as a promise.
- CI runs the build, format check, and the non-network test gate on every push and pull request;
  the network integration suite runs on a schedule.
