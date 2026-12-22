# Tasks

No new corpus cases: every behavior the split-out requirements state is already pinned by `woodcutter-step-reuse`, `clobber-prune-survives-step-reuse`, and the TypeScript planner and nogood tests named in the proposal. No code changes, so no build, test or format run is affected.

## 1. Confirm meaning is preserved

- [x] 1.1 Check that every clause of the two old descriptions appears in exactly one kept or added requirement. Verify: a word-level diff of each old description against the concatenated new descriptions shows only added connective words, with no dropped noun or modal.
- [x] 1.2 Check that each new scenario holds today. Verify:
  - The design's clobber check section and Deferred list contain no "conservative" claim about the current check and no disequality-constraint entry.
  - The expected values in `corpus/Domains/woodcutter-step-reuse.json` and `corpus/Soundness/clobber-prune-survives-step-reuse.json` match the scenarios.
  - `npm run test` in `typescript/` passes, which covers the corpus run, the determinism test, and the debug-only assertion.

## 2. Validate

- [x] 2.1 Run `openspec validate split-long-planning-requirements --strict` and verify it passes.
- [x] 2.2 Archive the change, then run `openspec validate --specs --strict` and verify it reports 14 passed and 0 failed.

## Workflow follow-up

- Open the PR (title `docs: …`; `openspec` is not an allowed scope), merge it once checks pass.
