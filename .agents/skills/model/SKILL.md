---
name: model
description: Check a Kiji protocol with a TLA+ model when tests cannot reach the interleaving or interruption that breaks it, and keep existing models in step with the code. Use before changing modeled code, when designing an ordering, lease, retry or crash-recovery step, or when a TLC run fails.
---

Tests run one schedule; a model runs every schedule of a small configuration. Model only
what a test cannot reach: an ordering across process interruption, two publishes sharing
`.kiji/cache`, a lease, a retry. Everything else gets a test (`bug`, `change`).

A model lives in `tests/<Name>/`: one `.tla` file, one configuration that must pass, a
`Check-<Name>.ps1` runner, a workflow that runs it, and a README whose table maps each action
to the C# that performs it. Use the shared `tests/Scripts/Check-TlaModel.ps1` runner for TLC, checksum verification and trace diagrams.
The model READMEs map the implementation for
[HTML publication](../../../tests/CachePublish/README.md),
[page reuse](../../../tests/PageReuse/README.md),
[shared image collection](../../../tests/SharedImages/README.md) and
[development reloads](../../../tests/DevRefresh/README.md).
`FormalModelTests` fails when a source file the README links is missing from the workflow's
path filter.

## Add a model

1. Write the one property authors depend on as an invariant, in their terms (the committed
   manifest points to a complete bundle), before writing actions.
2. Read the code first, then give each action the boundary of one operation that can be
   interrupted or interleaved. Comment the method each action follows; state what is assumed
   atomic and what is outside the model in the README.
3. Prove each invariant can fail: for every invariant except type invariants, add a
   configuration that reorders or drops one real step and must violate it, named for the
   mistake (`EarlyCollect.cfg`). The runner requires the expected exit code and violation
   for each; a property no mutation breaks checks nothing.
4. Keep the passing configuration small enough to finish in seconds and report its distinct
   states; the number goes in the pull request.

## When covered code changes

Read the README's mapping table against the diff before running anything.

- The model still describes the code: run the checker and cite its output.
- The code now does something the model does not: update the action, its comment and the
  table in the same change. Weaken an invariant only when a docs/content page, a test or the
  contract says the guarantee changed; otherwise the code is the bug.
- An action no longer has a corresponding operation: delete it rather than keep a model of
  code that is gone.

## Read a violation

TLC prints the shortest trace, and the runner draws it as a Mermaid diagram under
`artifacts/models/` (in CI, the job summary). Map each state to the C# line that produces it,
then label it:

- reproduced: a test in the lowest project that can hold it fails the same way;
- reachable: the steps happen in the shipped code, but no test forces the schedule yet;
- model-only: an assumption or action the code does not have; fix the model.

Reproduced and reachable go to `bug`, starting from the failing test.

## Report

A TLC pass is run evidence for the stated invariants, under the README's assumptions, for
the configuration's sizes only. Say which. Without Java 21 or the tools jar the model was not
checked; never report that as a pass.

```sh
dotnet pwsh tests/CachePublish/Check-CachePublish.ps1 [-ToolsJar <tla2tools.jar>]
```
