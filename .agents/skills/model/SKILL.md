---
name: model
description: Choose the check for behavior example tests cannot reach, a generated-input test for an input space or a TLA+ model for an ordering or interruption, and keep existing models in step with the code. Use when a requirement holds for every input, before changing modeled code, when designing an ordering, lease, retry or crash-recovery step, or when a TLC run fails.
---

An example test runs the cases someone wrote. Pick the stronger check by what breaks the
requirement; everything else stays an example test (`bug`, `change`).

| Breaks on | Check |
| --- | --- |
| An input nobody listed, with an oracle that does not come from the code under test: a second implementation, a round trip, a from-scratch build, a containment rule | Generated-input test on the real code, in the lowest project |
| An ordering across interruption, a lease, a retry, or two publishes sharing `.kiji/cache` | TLA+ model in `specs/<Name>/` |

Cancellation stops code only where it checks its token, so a test cannot place a crash
between two synchronous writes; that ordering needs a model. Proof assistants are out of
scope: they prove a hand-written model, not the C# that runs.

## Generated-input tests

1. State the property as a requirement an author relies on, then generate the inputs that
   threaten it: surrogates split across writes, `..` and separators, edit sequences.
2. Break the code the way the property guards against and show the test fails; say so in
   the pull request.
3. Write it with CsCheck. Its runs differ each time; a failure prints the seed and the
   smallest failing input, `CsCheck_Seed` replays it, and the fix commits that input as an
   example test.
4. Do not generate inputs for library behavior. A generator does not replace the edit
   kinds `IncrementalEquivalenceTests` needs.

## TLA+ models

Tests run one schedule; a model runs every schedule of a small configuration.

A model lives in `specs/<Name>/`: `<Name>.tla`, a `<Name>.cfg` whose `Protocol` passes, and
a README that maps each action to the C# it follows and states the assumptions. Run
`java specs/Check.java [<Name>...]` from the repository root.

### Add a model

1. Identify the operations whose order matters and the result an author can observe
   (the committed manifest points to a complete bundle). A single guard that can be
   exercised in an implementation test belongs in that test.
2. Read the code first, then give each action the boundary of one operation that can be
   interrupted or interleaved.
3. For every invariant but `TypeOK`, add a `Protocol` value that reorders or drops one real
   step, named for the mistake (`EarlyCollect`), to the module's `Mutations` record.
4. Keep the passing configuration small enough to finish in seconds.

### When covered code changes

Read the README's mapping table against the diff before running anything. When logic moves
or splits, update the mapping and the workflow's path filter together.

- The model still describes the code: run the checker and cite its output.
- The code now does something the model does not: update the action and the table in the
  same change. Weaken an invariant only when a docs/content page, a test or the contract says
  the guarantee changed; otherwise the code is the bug.
- An action no longer has a corresponding operation: delete it.

To see whether a model has the transitions you expect, run TLC with
`-dump dot,actionlabels <file>` on its passing configuration and read the graph.

### Read a violation

Map each state of TLC's trace to the C# line that produces it, then label it:

- reproduced: a test in the lowest project that can hold it fails the same way;
- reachable: the steps happen in the shipped code, but no test forces the schedule yet;
- model-only: an assumption or action the code does not have; fix the model.

Reproduced and reachable go to `bug`, starting from the failing test.

### Report

A TLC pass is run evidence for the stated invariants, under the README's assumptions, for
the configuration's sizes only. Say which. A run that did not reach TLC checked nothing.
