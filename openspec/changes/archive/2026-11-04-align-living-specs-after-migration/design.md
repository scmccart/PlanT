# Design: Align Living Specs After the OpenSpec Migration

## Context

`openspec/specs/` is meant to be the merged result of the archived deltas. A direct edit during
the migration split overlong requirements without a delta, and the replay left stale,
history-relative, and duplicated text. This change fixes both through deltas, then edits the
two Purpose sections that deltas cannot reach.

OpenSpec identifies scenarios by name, and `openspec validate` and `openspec archive` both refuse
a MODIFIED block that drops or renames a scenario the living spec has. That rule shapes every
decision below.

## Decisions

1. **Splits follow OpenSpec's split rule.** The spec-driven schema says: under MODIFIED, keep the
   header and every scenario and cut the description to one behavior; add each removed behavior
   as its own ADDED requirement with its own scenarios. So the original keeps the scenarios that
   pinned the split-off sentence, and each new requirement gets one new scenario that pins it
   from a different angle (for example "Precondition-bound parameter accepted" for unbindable
   parameters). The shortened descriptions and new requirement texts match the migration's direct
   split, adjusted only where decision 5 applies.
2. **The duplicate becomes the split.** "Branches that now survive may end unground" restated the
   sentence split off "The planner returns a plan or a failure result". It is RENAMED to "Ungrounded
   plan steps are failure values that do not end the search" and MODIFIED to carry that
   sentence, so one requirement remains and its history is traceable.
3. **Skeletons are replaced, not renamed.** The two `repository-layout` skeleton requirements are
   REMOVED and new workspace requirements ADDED, because their scenario names ("Skeleton gates
   pass") would otherwise have to survive a rename.
4. **The 20-tree woodcutter recovery is pinned as behavior once.** It stays under "A possible
   clobber constrains instead of pruning" ("Chopping another tree", stated with an ample
   iteration budget, matching the corpus case's `maxIterations`). The copy under "The
   completeness boundary is stated" keeps its name but now says only that the corpus pins the
   recovered plan, so the goal lies inside the stated boundary.
5. **Timeless wording in scenario bodies.** History-relative phrasing is rewritten in requirement
   text and scenario bodies. Scenario names cannot change, so three keep history-flavored titles
   ("Relocation loses no coverage", "Existing expectations unchanged", "A failing shuffle is
   reproducible in both languages") over timeless bodies.
6. **Finiteness is language-agnostic.** "A floating-point constant is never NaN or infinite" is
   observable behavior, so it belongs in `unification`. Negative-zero handling stays idiom:
   Rust and TypeScript normalize it, .NET relies on standard double equality.
7. **Corpus scenarios assert only what the corpus pins.** "Recovered plan pinned by properties"
   names the pinned length, total cost, and nodes expanded. That the plan avoids `tree7` is
   planner behavior, asserted in `regressive-planning`, not a corpus property.
8. **Purposes are edited directly after archiving.** OpenSpec deltas do not carry Purpose text,
   so `regressive-planning` and `repository-layout` Purposes are corrected in place.
