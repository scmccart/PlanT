# Proposal

## Why

Two requirements added by `planner-completeness-audit-followups` (#26) each pack several behaviors into one description: `regressive-planning`'s "The completeness boundary is stated" (585 characters) and `typescript-implementation`'s "Regressive planner returns sound plans or failure values" (570 characters). `openspec validate --specs --strict` fails on both: they are the only two specs out of 14 that fail. A requirement holding four or five rules is hard to cite and hard to check, because a reader can't tell which scenario pins which rule.

## What Changes

- `regressive-planning` / "The completeness boundary is stated": the description is cut to its one behavior, stating which solvable problems the planner can still miss. The header and all five scenarios are kept as they are. The two other behaviors the description carried become their own requirements, each with its own scenarios:
  - **The clobber check is documented as constraints**: the design and guide describe the check in terms of constraints (where they are recorded, that they are checked at resolve, regress and step-reuse discharge, and how standardize-apart renames them). They do not list disequality constraints as deferred or call the check conservative.
  - **Exhaustion is not described as proof of absence**: no user-facing document describes `SearchExhausted` as proof that no plan exists.
- `typescript-implementation` / "Regressive planner returns sound plans or failure values": the description is cut to its first behavior, lifted backward A* that returns a plan that achieves the goal or a definite failure value. The header and all five scenarios are kept as they are. The four other behaviors become their own requirements, each with its own scenarios:
  - **Step reuse discharges every achieved condition**
  - **The clobber check rejects only a forced clobber**
  - **Planning is a pure computation**
  - **The solution-node nogood invariant never throws for consumers**
- No requirement's meaning changes. Every rule in the old descriptions appears in exactly one new or kept requirement, in the same words where possible.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: one requirement's description is split. Two requirements are added, carrying the behaviors moved out of it.
- `typescript-implementation`: one requirement's description is split. Four requirements are added, carrying the behaviors moved out of it.

## Impact

- **Specs only.** No code, test, corpus, fixture or docs change. Every behavior the new requirements state already holds and is already pinned:
  - `corpus/Domains/woodcutter-step-reuse.json`: step reuse.
  - `corpus/Soundness/clobber-prune-survives-step-reuse.json`: a possible clobber is constrained, not pruned.
  - `typescript/tests/planner/planner_test.ts`, test "identical inputs produce identical plans and node counts twice": determinism.
  - `typescript/src/planner/debug_assert.ts`: the test-only invariant check.
  - `docs/designs/planner.md`, sections "The Clobber Check", "Completeness Boundary" and "Deferred": the documentation rules.
- **ADRs:** relies on ADR-0008 (step reuse) and ADR-0009 (complete clobber check through nogoods), whose behavior these requirements restate. Neither is extended or superseded.

## Out of Scope

- Any change to what a requirement means, or to a scenario's text.
- Other requirements that pass strict validation, even if they are long.
- The same split for the .NET or Rust specs. Their planner requirements already pass strict validation.
