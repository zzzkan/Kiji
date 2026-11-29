---
name: model
description: Check a Kiji protocol with a TLA+ model when tests cannot reach the interleaving or interruption that breaks it, and keep existing models in step with the code. Use before changing modeled code, when designing an ordering, lease, retry or crash-recovery step, or when a TLC run fails.
---

Tests run one schedule; a model runs every schedule of a small configuration. Model only
what a test cannot reach: an ordering across process interruption, two publishes sharing
`.kiji/cache`, a lease, a retry. Everything else gets a test (`bug`, `change`).

A model lives in `specs/<Name>/`: `<Name>.tla`, a `<Name>.cfg` whose `Protocol` must pass,
and a README whose table maps each action to the C# that performs it. The model READMEs map
the implementation for
[HTML publication](../../../specs/CachePublish/README.md),
[page reuse](../../../specs/PageReuse/README.md),
[shared image collection](../../../specs/SharedImages/README.md) and
[development reloads](../../../specs/DevRefresh/README.md).
`FormalModelTests` fails when a source file the README links is missing from the workflow's
path filter.

## Add a model

1. Write the one property authors depend on as an invariant, in their terms (the committed
   manifest points to a complete bundle), before writing actions.
2. Read the code first, then give each action the boundary of one operation that can be
   interrupted or interleaved. Comment the method each action follows; state what is assumed
   atomic and what is outside the model in the README.
3. Prove each invariant can fail: for every invariant except type invariants, add a
   `Protocol` value that reorders or drops one real step, named for the mistake
   (`EarlyCollect`), and list it in the module's `Mutations` record with the invariant it
   must violate.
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

TLC prints the shortest trace. Map each state to the C# line that produces it, then label it:

- reproduced: a test in the lowest project that can hold it fails the same way;
- reachable: the steps happen in the shipped code, but no test forces the schedule yet;
- model-only: an assumption or action the code does not have; fix the model.

Reproduced and reachable go to `bug`, starting from the failing test.

## Report

A TLC pass is run evidence for the stated invariants, under the README's assumptions, for
the configuration's sizes only. Say which. Without a JDK and the tools jar the model was not checked;
never report that as a pass.

```sh
java specs/Check.java [<Name>...]
```
