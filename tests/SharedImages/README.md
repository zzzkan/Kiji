# Shared image retention across publishes

Two pages can share an immutable image hash. Removing or re-rendering one page must
preserve every image still referenced by the committed manifest, even if publication
stops mid-collection. A completed collection must remove every retired image blob.

## Run

From the repository root with Java 21, run `dotnet tool restore` and then
`dotnet pwsh tests/SharedImages/Check-SharedImages.ps1`. Pass `-ToolsJar <path>` to
use a local copy of the pinned tools. The runner writes counterexamples to
`artifacts/models/SharedImages/traces.md`.

| Configuration | Expected result |
| --- | --- |
| `Ordered.cfg` | The two properties hold for all reachable states. |
| `OnlyFirstPage.cfg` | Taking the live hashes from one page lets collection delete an image still referenced by its neighbor. |
| `CollectBeforeCommit.cfg` | Collecting against the candidate before committing can delete a blob named by the current manifest. |
| `SkipCollection.cfg` | Returning before collection finishes can leave a retired blob after a successful publish. |

## Implementation boundaries

| Action | C# operation |
| --- | --- |
| `Plan` | [IncrementalBuildPlanner.CreatePlanAsync](../../src/Kiji.Core/Generation/IncrementalBuildPlanner.cs) selects carried pages. [SiteEngine](../../src/Kiji.Hosting/SiteEngine.cs) assembles those entries with newly rendered pages. The candidate records each page's image hash. |
| `StoreOne` | `IncrementalBuildPlanner.CreatePageEntry` stores each rendered output. `SaveManifest` calls [ArtifactCache.EnsureStored](../../src/Kiji.Core/Incremental/ArtifactCache.cs) for every additional output. Successful creation of one content-addressed blob is atomic. |
| `Commit` | `IncrementalBuildPlanner.SaveManifest` replaces the manifest after all referenced blobs exist. On an unchanged publish the same references remain current. |
| `CollectOne`, `Complete` | `IncrementalBuildPlanner.Collect` takes the union of output hashes from every committed page. `ArtifactCache.Collect` deletes retired blobs individually before returning. |
| `Stop` | Process termination releases the [cache lease](../../src/Kiji.Core/Incremental/CacheLease.cs). The next `SiteEngine` publish starts from the persistent manifest and blobs. |

The model begins with two pages sharing one hash. Each publish chooses one reference per
page from two hashes or no reference. Carrying a page keeps its hash. Rendering can keep
or change it. Removing the page and removing its last image have the same effect here.
Successive publishes can keep both hashes live, lose the last reference, or retry with
the same references after a crash. Extra blobs are allowed until collection finishes.

The abstraction assumes a single lease holder, complete initial blobs, exclusive cache
ownership and atomic blob creation and manifest replacement. It projects the cache down
to final image blob names and per-page hashes. Input tracking, recipe repair, HTML,
output-directory reconciliation, temporary files, disk corruption and power loss lie
outside these properties. The [shared-image integration tests](../Kiji.Tests/IncrementalBuildTests.cs)
exercise the reference bookkeeping, repair and coexistence of custom processor versions on disk.
