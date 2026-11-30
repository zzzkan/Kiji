# HTML cache publication

When two publishes share a cache and one stops midway, the next publish must never open a
`manifest.json` that points to an incomplete or deleted HTML bundle, whether it writes a new
bundle, reuses the bundle with new output stamps, or reuses the whole manifest. After a crash
releases the lease, the remaining publish must still be able to advance.

## Protocols

| Protocol | Result |
| --- | --- |
| `Ordered` | Every invariant holds. |
| `EarlyPublish` | Replacing the manifest while the bundle is being written exposes a partial bundle. |
| `EarlyCollect` | Deleting the old bundle before replacing the manifest leaves its reference dangling. |
| `DiscardPublished` | Deleting the new bundle on failure after the manifest names it leaves its reference dangling. |
| `NoLease` | Two attempts write at once. |
| `RewriteUnchanged` | Rewriting an unchanged manifest changes its write ID. |
| `SkipStampWrite` | Changed stamps are not persisted. |
| `LockByExistence` | Treating a leftover lock file as a held lease blocks the next publisher after a crash. |

## Implementation

| Action | Operation |
| --- | --- |
| `Acquire` | [SiteEngine](../../src/Kiji.Hosting/SiteEngine.cs) takes the [exclusive file handle](../../src/Kiji.Core/Incremental/CacheLease.cs) before loading the previous manifest. |
| `BeginBundle`, `FinishBundle` | [IncrementalBuildPlanner.SaveManifest](../../src/Kiji.Core/Generation/IncrementalBuildPlanner.cs) writes a fresh HTML bundle and closes the stream. |
| `ReplaceManifest` | `WriteManifest` calls [ArtifactCache.WriteAtomic](../../src/Kiji.Core/Incremental/ArtifactCache.cs), which moves a temporary file over `manifest.json`. |
| `ReuseBundle` | When options, code dependencies and entries match, `SaveManifest` keeps `previous.HtmlFile` and calls `WriteManifest` only when `_stampsChanged` is true or `OutputStampsValid` is false. |
| `Discard` | `SaveManifest`'s `catch` deletes the new bundle when writing it or the manifest throws, before rethrowing. |
| `CollectOne`, `Release` | `IncrementalBuildPlanner.Collect` keeps the bundle its manifest names and deletes the others one at a time; `SiteEngine` holds the lease until publication exits. |
| `Crash` | Process termination closes the handle; `CacheLease.AcquireAsync` reopens the existing lock file with exclusive sharing. |

## Traces

[CachePublicationTrace](../../src/Kiji.Core/Incremental/CachePublicationTrace.cs) reports each
step above, while the lease is held, to an observer that only tests set.
`IncrementalBuildTests.CachePublish_RecordsTheTraceTheModelReplays` publishes real sites
through each scenario in `traces/` and fails unless the recorded steps equal the committed
file; `java specs/Check.java CachePublish` replays every file through `CachePublishTrace.tla`
and fails unless each event is an enabled action and every invariant holds along the way.
Together they check that the shipped code takes these paths of the model, not that it takes
only paths of the model.

Attempts are named in the order they take the lease and bundles by the attempt that wrote
them (`old` for the one published before recording). `Abort` is the release of a publish that
threw: tests inject the exception after a chosen step, which runs the `catch` and `finally`
blocks that process termination would skip, so `Crash` without cleanup is not recorded.

## Assumptions

One valid bundle and two attempts. File locking is exclusive and a same-directory move is
atomic. `writtenBy` stands for the stamp values, so retaining a manifest differs from
rewriting one that names the same bundle. `RetryCanAdvance` asks only that a step is
enabled; scheduling, time bounds and whether the host starts another publish are outside the
model, as are power-loss durability, image blobs, the output directory and which pages the
planner reuses.
