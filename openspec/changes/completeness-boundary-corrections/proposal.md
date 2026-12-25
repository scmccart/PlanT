# Proposal

## Why

The documents describe the planner's limits wrongly. `docs/designs/planner.md` says a solvable goal is missed "in exactly three ways". The December 2026 audit (`docs/investigations/2026-12-planner-audit/report.md`) found that two of the three are one cause, and that a further cause is missing from the list. In worlds built around movement and carrying, the audit measured, on the Rust port, 8 of 80 solvable goals found in a four-room courier world and 8 of 94 in a keys-and-doors world. "Put the parcel in the lab", a four-step goal with one condition, runs to the 20,000-iteration limit. No guide says this, so a host author meets it with no warning.

This change corrects the words and pins the measured limit. It does not change what the planner does.

## What Changes

- **The design's "Completeness Boundary" is rewritten** to list known causes without claiming the list is complete:
  - Unground solutions (ADR-0005), unchanged in substance.
  - Selection. Selecting a condition fixes its achiever as the last step of the remaining plan, and the search never revisits that choice. Tied-selection reach and selection commitment, listed today as two classes, become two forms of this one cause.
  - Movement and carrying. The backward search builds condition sets no real state satisfies, such as the robot in two rooms at once, and keeps extending them, so the call runs to a bound instead of exhausting. The text gives the audit's figures and says the cause is measured and **not fully diagnosed**. It offers no theory as fact and chooses no fix.
- **Name dependence is stated as a known property of selection.** The last tie-break stage compares names. The audit measured, on the Rust port, that consistently renaming predicates changed success or failure in 29 of 4,000 generated worlds, and renaming constants in 9 of 4,000; some of those cases were decided by the iteration limit (`soundness.md` section 7).
- **The guide says plainly that fetch-and-carry goals commonly fail today**, with the audit's figures, its courier example, and the workarounds the documents already give. It says which of those the audit did not measure.
- **The guide tells an author how to recognise the unground cause**: an operator parameter that the add list mentions and no precondition does, used where the search has no constant to put there. It keeps the two existing remedies.
- **Standing claims the audit contradicted are corrected** in the living documents: "three remaining causes" in `docs/guide/concepts.md`, "three remaining classes" in `corpus/FORMAT.md`, "Unsolvable goals are discovered by search exhaustion" in the design's "Performance Controls", and the design's unmeasured statement that lifting selection commitment has the cost profile of `branchOverTiedConditions`.
- **Three ADRs gain a dated amendment note**, in the form ADR-0008 used on 2026-11-04. The original text stays.
  - ADR-0009: decision 12 cites "decision 9's admissibility argument", but decision 9 says `h` is not admissible. The note also says how the spec requirement "Constraints are renamed with their branch and distinguish nodes" is to be read beside decisions 6 and 8, and that the three-class account is withdrawn.
  - ADR-0008: the canonical order of decision 4 makes results depend on names, and the "reachable limit" it records is the same cause as ADR-0009's "selection commitment".
  - ADR-0001: the risk it records ("long plans in large domains may search poorly") is smaller than what was measured, and exhaustion does not identify an unsolvable goal.
- **Two corpus scenarios pin the movement cause** in the audit's courier world: the four-step parcel goal and the six-step badge goal, each under a small explicit `maxIterations`, expecting `iterationLimitReached`. Each description names the plan that exists.
- **Three corpus descriptions stop citing "class 3"**, a number the design no longer uses. Their names and expectations do not change.
- **The agent plugin's skill text is corrected** where it understates the limit, and the packages are rebuilt.

No public API changes. No planner, fact-store or unification code changes.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: the requirement "The completeness boundary is stated" changes. It now asks for known causes rather than a fixed list of three, treats tied-selection reach and selection commitment as one cause, and adds the movement cause, the name dependence, the plain statement about fetch-and-carry, and how to recognise the unground cause.
- `scenario-corpus`: adds a requirement that the corpus pins the movement-and-carry limit.

## Impact

- Documents: `docs/designs/planner.md` ("Completeness Boundary", "Heuristic and Ordering", "Performance Controls"), `docs/guide/concepts.md`, `docs/guide/tutorials/04-performance-controls.md`, `docs/guide/performance.md`, `docs/guide/visualizer.md`, `corpus/FORMAT.md`.
- ADRs: dated amendment notes in `docs/adr/0001-…`, `0008-…` and `0009-…`.
- Corpus: two new scenarios under `corpus/Domains/`; three descriptions edited. A corpus change runs the test suites of all three ports.
- Plugin: `plugins/src/plugins/plant/skills/plant-language/references/modeling.md` and `plugins/src/plugins/plant/skills/plant-embedding/SKILL.md`, then the generated `plugins/dist/` and marketplace file.
- Code: none. The three corpus runners discover the new files without change.
- Release: none. No library behaviour changes, so the pull request carries a `docs` title with no scope, and under ADR-0007 a `docs` change causes no release on its own. Plugin changes cause no release.
- Ordering: the two new scenarios are decided by an iteration cap. They are repeatable only once candidate order is, which change `deterministic-candidate-order` provides. The corpus tasks wait until that change is archived; the document tasks do not. See design.md, D11.
- Change `look-ahead-tie-break` also modifies "The completeness boundary is stated". The audit recommends shelving it. If it is kept, whichever of the two is archived second restates the requirement from the other's result.

ADRs:

- Relies on: ADR-0001 (backward search; the decision stands), ADR-0002 (a tripped bound is a failure value, which is what the new scenarios expect), ADR-0004 (one contract and one corpus for every port), ADR-0005 (unground plan steps), ADR-0007 (which changes cause a release), ADR-0008 and ADR-0009 (condition selection and the clobber check), ADR-0013 (the plugin is guidance derived from the shared contract).
- Extends, by dated amendment note: ADR-0001, ADR-0008, ADR-0009. No decision in any of them changes.
- Supersedes: none. No new ADR is needed, because no decision is made.

## Out of Scope

- Fixing the selection cause. That is change `revisit-condition-selection`, which will modify the same requirement again. This change stands on its own if that one never lands.
- Fixing or further diagnosing the movement cause. The audit names exclusive facts, a better backward heuristic, and a forward engine for small stores as things to explore. Some of these depart from ADR-0001 and need an ADR before any proposal. None is proposed here.
- A language-server lint for parameters that only the add list mentions.
- Making results independent of names.
- The reproducibility and resource-bound defects the audit found. Changes `deterministic-candidate-order` and `created-node-limit` own them.
- Rewording the spec requirement "Constraints are renamed with their branch and distinguish nodes". The mismatch with ADR-0009 is confirmed and is recorded in the ADR note. The requirement itself is left for a change that touches duplicate detection, where it becomes load-bearing.
- The visualizer tool's own text. Its walking preset and its iteration-limit message ("A higher limit gives it longer") are code under `tools/visualizer/`. Only the visualizer guide's pointer to the design is reworded here.
- Archived changes. They are immutable, including the Epic 16 design whose miss counts do not add up.
- Other gaps `history.md` lists that are not claims about the boundary: the three behaviours the design leaves unspecified, the pseudocode's missing groundness check, and the name of `clobber-conservative-prune`.
