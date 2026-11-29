# Check incremental reuse of one page

A page that reads a tracked file must publish the same HTML as a fresh render of
the observed input. An entry with an unknown dependency kind must go through the
renderer, even when its bytes happen to match. The model starts with a previously
successful publish and explores both planning a carry and verifying a new render
while the author edits the file.

From the repository root with Java 21 on the path, run `dotnet tool restore`, then
`dotnet pwsh tests/PageReuse/Check-PageReuse.ps1`. Pass `-ToolsJar /path/to/tla2tools.jar`
to use the pinned release offline. The runner writes counterexample diagrams to
`artifacts/models/PageReuse/traces.md`.

| Action | Corresponding operation |
| --- | --- |
| Init, Plan | [IncrementalBuildPlanner.CreatePlanAsync and CanSkipAsync](../../src/Kiji.Core/Generation/IncrementalBuildPlanner.cs) load the previous entry, inspect each stored dependency's kind and fingerprint, and verify the cached HTML against the recorded output hash. |
| PublishCarried | [SiteEngine.PublishAsync](../../src/Kiji.Hosting/SiteEngine.cs) adds a verified entry from the plan to the new manifest. |
| Render | SiteEngine renders a page and [BuildDependencyRecorder](../../src/Kiji.Core/Incremental/BuildDependencyRecorder.cs) records the file fingerprint it observed. |
| EditWhileVerifying | An external edit can occur between the render's read and the planner's rehash. The [input-change test](../Kiji.Tests/IncrementalBuildTests.cs) forces this ordering on a real file. |
| VerifyAndPublish | SiteEngine joins `IncrementalBuildPlanner.VerifyInputs` before `SaveManifest`. A mismatch prevents publication. |

| Configuration | Expected outcome |
| --- | --- |
| Checked | Both invariants hold. |
| IgnoreFingerprint | Carrying HTML for a changed dependency publishes the previous version. |
| AcceptUnknown | Accepting an unknown kind carries a page that needs to render. |
| TrustCachedHtml | Skipping the HTML hash check publishes damaged bytes even when the input matches. |
| SkipInputVerification | An edit after the render's read leaves the published HTML stale. |

The model fixes the route, parameters, options and code identity. It has one
deterministic page reading one existing file with two distinguishable contents;
the output identifies the input version, and hash collisions are excluded. An entry
has valid metadata except that its dependency kind may be unknown. The bundle
slice can be intact, missing or damaged independently of the input. The model
assumes a carried page's file stays stable after planning observes it, and a
rendered page's file stays stable after its final verification. A publisher cannot
take an atomic snapshot of external writers. Images, output stamps, untracked reads,
and value, collection and asset dependencies are outside this model.
