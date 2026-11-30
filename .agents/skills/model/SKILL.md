---
name: model
description: Check a Kiji protocol with a TLA+ model when tests cannot reach the interleaving or interruption that breaks it, and keep existing models in step with the code. Use before changing modeled code, when designing an ordering, lease, retry or crash-recovery step, or when a TLC run fails.
---

Tests run one schedule; a model runs every schedule of a small configuration. Model only
what a test cannot reach: an ordering across process interruption, two publishes sharing
`.kiji/cache`, a lease, a retry. Everything else gets a test (`bug`, `change`).

A model lives in `specs/<Name>/`: `<Name>.tla`, a `<Name>.cfg` whose `Protocol` passes, and
a README that maps each action to the C# it follows and states the assumptions. Run
`java specs/Check.java [<Name>...]` from the repository root.

## Add a model

1. Identify the operations whose order matters and the result an author can observe
   (the committed manifest points to a complete bundle). A single guard that can be
   exercised in an implementation test belongs in that test.
2. Read the code first, then give each action the boundary of one operation that can be
   interrupted or interleaved.
3. For every invariant but `TypeOK`, add a `Protocol` value that reorders or drops one real
   step, named for the mistake (`EarlyCollect`), to the module's `Mutations` record.
4. Keep the passing configuration small enough to finish in seconds.

## When covered code changes

Read the README's mapping table against the diff before running anything. When logic moves
or splits, update the mapping and the workflow's path filter together.

- The model still describes the code: run the checker and cite its output.
- The code now does something the model does not: update the action and the table in the
  same change. Weaken an invariant only when a docs/content page, a test or the contract says
  the guarantee changed; otherwise the code is the bug.
- An action no longer has a corresponding operation: delete it.

## Replay traces

A model checks a design; a trace checks that the shipped code takes the model's paths. A
model with `traces/` has a `<Name>Trace.tla` that maps each recorded event to its action, and
`Check.java` requires every committed trace to be accepted with all invariants holding.

- The code reports steps through an internal `AsyncLocal` observer that only tests set, at
  the boundary its action names, while the lease or lock that orders it is held.
- A test in the lowest project that can publish records each scenario and fails unless the
  steps equal `traces/<scenario>.trace`. Name nondeterministic values by role (attempts by
  lease order, bundles by writer), so the file is the same on every run.
- Inject a failure by throwing from the observer after a step; name its release separately
  (`Abort`), since the code's cleanup runs and a process kill's would not.
- When the code's steps change on purpose, replace the file with the test's output and rerun
  the checker. A rejected event is labeled like a violation below.

`CachePublish` is the example.

To see whether a model has the transitions you expect, run TLC with
`-dump dot,actionlabels <file>` on its passing configuration and read the graph.

## Read a violation

Map each state of TLC's trace to the C# line that produces it, then label it:

- reproduced: a test in the lowest project that can hold it fails the same way;
- reachable: the steps happen in the shipped code, but no test forces the schedule yet;
- model-only: an assumption or action the code does not have; fix the model.

Reproduced and reachable go to `bug`, starting from the failing test.

## Report

A TLC pass is run evidence for the stated invariants, under the README's assumptions, for
the configuration's sizes only. Say which. A run that did not reach TLC checked nothing.
