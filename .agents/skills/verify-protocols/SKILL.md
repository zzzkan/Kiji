---
name: verify-protocols
description: Check Kiji's cache publication, shared image retention and dev reload protocols with the TLA+ models in specs/, which explore every interleaving and crash point tests cannot reach. Use when a change touches the code listed under Coverage, when designing an ordering, lease, retry or crash-recovery step, or when specs/Check.java fails.
---

# Verify Kiji's protocols with TLA+

Tests run one schedule. A model runs every schedule of a small configuration. Kiji's models
check the orderings that break when a publish crashes midway, two publishes share
`.kiji/cache`, or the dev server reloads while a page is rendering. Model only what a test
cannot reach; everything else gets a test.

## Coverage

Last confirmed to describe the code on 2026-12-27. Move this date forward only after you
have read every covered file changed since then against the model's Implementation table
and run the checker. The commit that last changed the date is the one to compare with; a
hash written here would not survive a squash merge.

| Model | Property | Harm when it breaks | Covered code |
| --- | --- | --- | --- |
| `CachePublish` | `manifest.json` always names a complete HTML bundle, even if a publish stops at any point; only one publish writes at a time; a crashed publish never blocks the next. | The next publish restores pages from a partial or deleted bundle: broken or stale HTML, or every later publish fails. | `BuildCache.SaveManifest`, `WriteManifest`, `Collect`; `OutputTree.Reconcile`; `ArtifactCache.WriteAtomic`; `CacheLease.AcquireAsync`; the lease and `SaveManifest` call in `SiteEngine.PublishAsync` |
| `SharedImages` | Every image the committed manifest references exists, even if collection stops midway, and a completed publish removes every retired image. | Published pages link to deleted images, or the cache grows without bound. | `IncrementalBuildPlanner.CreatePlanAsync`, `CreatePageEntry`; `BuildCache.SaveManifest`, `Collect`; `ArtifactCache.EnsureStored`, `ArtifactCache.Collect`; page entries in `SiteEngine` |
| `DevRefresh` | A reload retires custom images only when no page or shared Markdown render can still write them. | The dev server deletes an image a render is writing: a broken image or a failed request. | `DevServer.HandlePageAsync`, `QueueContentRefresh`, `CollectRetiredImages`; `SharedRenderLifetime.RunAsync`, `DisposeAsync`; `MarkdownContent.GetSharedRender` |

Files: `src/Kiji.Core/Generation/IncrementalBuildPlanner.cs`,
`src/Kiji.Core/Generation/OutputTree.cs`, `src/Kiji.Core/Incremental/`,
`src/Kiji.Hosting/SiteEngine.cs`, `src/Kiji.Hosting/DevServer.cs`,
`src/Kiji.Core/Rendering/SharedRenderLifetime.cs`, `src/Kiji.Markdown/MarkdownContent.cs`.
The path filter in `.github/workflows/specs.yml` lists the same files; change both together.

To see whether a change touches covered code:

```sh
confirmed=$(git log -1 --format=%h -G'^Last confirmed' -- .agents/skills/verify-protocols/SKILL.md)
git diff --name-only "$confirmed" -- src/Kiji.Core/Generation/IncrementalBuildPlanner.cs src/Kiji.Core/Generation/OutputTree.cs src/Kiji.Core/Incremental src/Kiji.Hosting/SiteEngine.cs src/Kiji.Hosting/DevServer.cs src/Kiji.Core/Rendering/SharedRenderLifetime.cs src/Kiji.Markdown/MarkdownContent.cs
```

## Run

```sh
java specs/Check.java [CachePublish|SharedImages|DevRefresh ...]
```

From the repository root, with JDK 17 or later. The script fetches the pinned TLA+ tools
1.7.4 through mise. Without mise, download
`https://github.com/tlaplus/tlaplus/releases/download/v1.7.4/tla2tools.jar` and set
`TLA2TOOLS` to its path; the script checks its SHA-256. All models finish in about 10 s. CI
runs the same command when a covered file changes.

Each line is one run of a model's configuration with one `Protocol`:

- `ok    CachePublish/Ordered: passes (...)`: `Ordered` is the shipped design. Every invariant
  holds in every reachable state.
- `ok    CachePublish/EarlyCollect: violates ManifestPointsToCompleteBundle as required`: each
  other protocol is a mutation, one real step reordered or dropped, recorded in the module's
  `Mutations` record. It must violate the invariant it names, which proves the invariant can
  fail.
- `FAIL  ...` prints TLC's output, including the trace. The exit code is nonzero.

## When covered code changes

Read the model's Implementation table (below the Protocols table in each model's `README.md`)
against the diff before running anything.

1. **The model still describes the code.** Run the checker and cite its output.
2. **The code now orders or guards a step differently.** Change the `Ordered` behavior of the
   matching action in `specs/<Model>/<Model>.tla` to do what the code now does, then run the
   checker. A model that stays unchanged while the code changes checks nothing.
3. **An action no longer has a corresponding operation.** Delete it, and its mutation.
4. **New operations that can interleave or be interrupted.** Add an action with the boundary
   of one such operation, a row in the Implementation table, and a mutation that reorders or
   drops it.

When logic moves between files or functions, update the Implementation table, the Coverage
table above and the workflow path filter together. Weaken an invariant only when a
docs/content page or a test says the guarantee changed; otherwise the code is the bug.

## Read a failure

1. If a mutation passes, the invariant no longer catches that mistake: the model lost the
   step the mutation changes. Fix the model.
2. If `Ordered` fails, map each state in TLC's trace to the C# line that produces it, and tell
   it as steps in the code's words: "publish a writes `html-a.bin`, publish a deletes
   `html-old.bin`, publish a crashes before `WriteAtomic`, `manifest.json` names the deleted
   bundle". Then label it:
   - reproduced: a test in the lowest project that can hold it fails the same way;
   - reachable: the steps happen in the shipped code, but no test forces the schedule yet;
   - model-only: an assumption or action the code does not have; fix the model.
3. Reproduced and reachable are product bugs. Report them with the trace; fix the code, never
   the invariant, and only when asked.

pstack users can read a trace or a passing model with `/statechart`, which tells the shortest
violating path in plain words or charts the states.

## Add a model

A model lives in `specs/<Name>/`: `<Name>.tla`, a `<Name>.cfg` whose `Protocol` is
`"Ordered"`, and a `README.md` with the property, a Protocols table, an Implementation table
that maps each action to the C# it follows, and its Assumptions.

- Identify the operations whose order matters and the result an author can observe. A single
  guard a test can exercise belongs in that test.
- Read the code first, then give each action the boundary of one operation that can be
  interrupted or interleaved.
- For every invariant but `TypeOK`, add a mutation named for the mistake (`EarlyCollect`) to
  the `Mutations` record.
- Keep the configuration small enough to finish in seconds, add the model to Coverage, and
  add its files to the workflow path filter.

## Report

A pass is evidence for the stated invariants under the model README's assumptions, for the
configuration's sizes only: two attempts and one bundle for `CachePublish`, two pages for
`SharedImages`, one reload, page and shared render for `DevRefresh`. Durability across power
loss, the output directory, input tracking and which pages are reused are outside every
model. A run that did not reach TLC checked nothing.
