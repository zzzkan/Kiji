---
name: refactor
description: Restructure Kiji code without changing what authors get, such as moving code between projects, collapsing layers, renaming or reshaping internals. Use when behavior must stay identical; a found bug or missing feature goes to bug or change instead.
---

1. Pin the behavior before moving anything. Existing tests count only if they fail when the
   behavior breaks; for publish output, compare a baseline package with the candidate with
   `dotnet pwsh .agents/skills/measure/scripts/Measure-Publish.ps1`, which fails when generated
   files differ. Compiling is not a pin.
2. Name the target shape: where each piece of state lives, which project owns each type, and
   what a reader traces to answer "where does X come from?". The reshape must delete branches,
   layers or invalid states, not add indirection.
3. Subtract first: delete dead code, one-caller wrappers and redundant checks, then reshape.
   Migrate every caller and delete the old API in the same change. Spot-check renames in
   strings, docs and skills; `GuidanceTests` catches stale paths and test names in guidance.
4. Move in steps that each keep the pin green, and commit them in that order: subtraction,
   reshape, cleanup.
5. Revert the change if it does not lower reader load somewhere: fewer layers between a
   question and its answer, or less mutable state to hold in mind.

Done: the pin passes unchanged, and the pull request names it and states what got simpler.
