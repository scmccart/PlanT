# Tasks: Align Living Specs After the OpenSpec Migration

## 1. Record the requirement splits

- [x] 1.1 Revert the direct split in `openspec/specs/` and restate it as MODIFIED and ADDED deltas in `operator-schemas`, `regressive-planning`, `scenario-corpus`, and `typescript-implementation`

## 2. Bring stale requirements current

- [x] 2.1 `repository-layout`: replace the skeleton requirements with workspace requirements; restate the CI path-filter requirement against `.github/workflows/*.yml`
- [x] 2.2 `unification`: add the finite floating-point constant requirement
- [x] 2.3 `rust-implementation`: add planner conformance to step reuse and the complete clobber check, checked against `rust/crates/plant-planner`

## 3. Make wording timeless and remove duplicates

- [x] 3.1 Reword history-relative scenarios and requirements in `regressive-planning`, `scenario-corpus`, and `typescript-implementation`
- [x] 3.2 Rename "Branches that now survive may end unground" into the split-off ungrounded-step requirement and pin the 20-tree woodcutter recovery as planner behavior once
- [x] 3.3 Limit "Recovered plan pinned by properties" to what `corpus/Soundness/clobber-prune-survives-step-reuse.json` pins
- [x] 3.4 Say "cancellation signal" in `regressive-planning`

## 4. Validate and archive

- [x] 4.1 `openspec validate align-living-specs-after-migration --strict`, archive, then correct the `regressive-planning` and `repository-layout` Purpose sections
- [x] 4.2 `openspec validate --all --strict` and `openspec validate --archived --strict` pass
