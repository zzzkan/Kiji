# TLA+ specs

Tests run one schedule; a model runs every schedule of a small configuration. Model only what
a test cannot reach: an ordering across process interruption, two publishes sharing
`.kiji/cache`, a lease, a retry. Everything else gets a test.

Run `java specs/Check.java [<Name>...]` from the repository root (JDK 17 or later and mise,
which fetches the pinned tla2tools.jar, or set `TLA2TOOLS` to that jar).

## Layout

A model lives in `specs/<Name>/`: `<Name>.tla`, a `<Name>.cfg` whose `Protocol` passes, and a
README that maps each action to the C# it follows and states the assumptions.

- Each action has the boundary of one operation that can be interrupted or interleaved.
- For every invariant but `TypeOK`, the module's `Mutations` record holds a `Protocol` value
  that reorders or drops one real step, named for the mistake (`EarlyCollect`).
- The passing configuration finishes in seconds.

## When covered code changes

Read the README's mapping table against the diff before running anything. When logic moves or
splits, update the mapping and the path filter in `.github/workflows/specs.yml` together.

- The code now does something the model does not: update the action and the table in the
  same change. Weaken an invariant only when a docs/content page, a test or the contract says
  the guarantee changed; otherwise the code is the bug.
- An action no longer has a corresponding operation: delete it.

To see whether a model has the transitions you expect, run TLC with
`-dump dot,actionlabels <file>` on its passing configuration and read the graph.

## Reading a violation

Map each state of TLC's trace to the C# line that produces it, then label it:

- reproduced: a test in the lowest project that can hold it fails the same way;
- reachable: the steps happen in the shipped code, but no test forces the schedule yet;
- model-only: an assumption or action the code does not have; fix the model.

A pass is evidence for the stated invariants, under the README's assumptions, for the
configuration's sizes only.
