---
name: refactor
description: Restructure Kiji code without changing what authors get, such as moving code between projects, collapsing layers, renaming or reshaping internals. Use when behavior must stay identical; a found bug or missing feature goes to bug or change instead.
---

1. Pin the behavior before moving anything: tests that fail when it breaks, and for publish
   output `dotnet pwsh .agents/skills/measure/scripts/Measure-Publish.ps1`, which fails when a
   generated file differs between two packages.
2. Delete dead code, one-caller wrappers and redundant checks first, then reshape. Migrate
   every caller and delete the old API in the same change.
3. Commit in steps that each keep the pin green.
4. Revert it if nothing got simpler: fewer layers to trace or less mutable state.
