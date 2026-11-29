# Incremental reuse of one page

A page that reads a tracked file must publish the same HTML as a fresh render of the input it
observed, and an entry with an unknown dependency kind must render even when its bytes match.

## Protocols

| Protocol | Result |
| --- | --- |
| `Checked` | Every invariant holds. |
| `IgnoreFingerprint` | A changed dependency carries the previous HTML. |
| `AcceptUnknown` | An unknown dependency kind is carried. |
| `TrustCachedHtml` | Damaged cached HTML is published. |
| `SkipInputVerification` | An edit after the render's read publishes stale HTML. |

## Implementation

| Action | Operation |
| --- | --- |
| `Plan` | [IncrementalBuildPlanner.CreatePlanAsync and CanSkipAsync](../../src/Kiji.Core/Generation/IncrementalBuildPlanner.cs) check each stored dependency's kind and fingerprint and the cached HTML's hash. |
| `PublishCarried` | [SiteEngine.PublishAsync](../../src/Kiji.Hosting/SiteEngine.cs) adds the verified entry to the new manifest. |
| `Render` | SiteEngine renders the page; [BuildDependencyRecorder](../../src/Kiji.Core/Incremental/BuildDependencyRecorder.cs) records the fingerprint it read. |
| `EditWhileVerifying` | An author edits the file between the render's read and the rehash. |
| `VerifyAndPublish` | SiteEngine joins `IncrementalBuildPlanner.VerifyInputs` before `SaveManifest`; a mismatch fails the publish. |

## Assumptions

One deterministic page reads one file with two distinguishable contents; hash collisions are
excluded. Edits happen only between a render's read and its verification: a carried page
publishes the input planning observed, and a verified input stays stable until the manifest is
written. Images, output stamps, untracked reads and value, collection and asset dependencies
are outside the model.
