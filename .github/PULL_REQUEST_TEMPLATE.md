## What changed

<!-- The behavior a caller sees, not a file-by-file narration. Link the issue when there is one. -->

## Verification

- [ ] `./gate.sh` is green (build, format, every non-network suite)
- [ ] A public API change deliberately updated `tests/ReLib.ApprovalTests/ApprovedApi` and names
      what breaks for callers
- [ ] `CHANGELOG.md` has an `Unreleased` entry for anything a consumer would notice
- [ ] A new or changed loader is described by metadata/tier data, not by an executor branch
- [ ] If cached metadata changed shape, `CachingMetaSource.CacheSchema` was bumped

## Security

<!-- Remove when not applicable. Say whether the change touches credentials, path confinement,
     archive limits, digest/size verification, or process invocation. -->
