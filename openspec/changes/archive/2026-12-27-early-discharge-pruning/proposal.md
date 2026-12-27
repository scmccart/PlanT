# Proposal

**Status:** Approved on 2026-12-27.

> Relies on ADR-0001, ADR-0004, ADR-0007, ADR-0008, ADR-0009, ADR-0014, ADR-0018 and ADR-0019.
> Adds dated amendment notes to ADR-0014 and ADR-0019. Supersedes none and needs no new ADR: no
> plan, failure kind or node count changes.

## Why

One expansion can examine millions of ways to apply an operator and reject almost all of them. The planner decides, for each other condition, whether the operator supplies it or it stays needed, and checks for a conflict only once every choice is made. With `k` such conditions that is up to `2^k` complete branches, even when the first choice already settled that none can work.

- On `movement-with-locks/keys.plain`, goal `hasGem, inVault, vaultLocked`, the TypeScript port examined 2,098,738 branches in 700 iterations. 2,097,173 were rejected because the operator deletes a fact the plan still needs.
- On the same world, goal `inHall, vaultUnlocked, vaultLocked` did not return within about 4 minutes at 250 iterations. This blocks `solve-rate-yardstick`: no baseline can be generated, and lowering the iteration limit does not help.
- Audit seed 62211 under default options did not return in 120 seconds.

Neither the iteration cap nor the created-node limit counts this work. ADR-0019 records the gap in its consequences.

## What Changes

- The discharge walk abandons a partial branch as soon as no completion of it can become a node: the operator deletes a fact the branch keeps, or one that it can no longer supply, or a constraint recorded earlier is violated. These are the two checks the planner makes today, made earlier.
- Nothing else about the search changes: the same nodes are created, in the same order, with the same numbers, and the same plan or failure is returned. The exception is a call decided by a timeout or by cancellation, which can now get further.
- An observer receives **one rejection for each abandoned partial branch**, where it now receives one for each complete branch under it. Reasons and event kinds stay as they are. A host that counts rejections sees fewer.
- The tie-break between conditions scores each functor and arity once, not each condition. The result is the same.
- One corpus scenario and one trace fixture pin the behaviour.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: adds that a branch that cannot be completed is abandoned early, and aligns the three requirements that speak of discharge branches with it.
- `search-observation`: a rejection may stand for every way of applying the operator that shares the rejected choices.
- `scenario-corpus`: adds the scenario that pins the early stop.

## Impact

- Code: the discharge walk, the regress move and the tie-break in `dotnet/src/PlanT/Planning/Planner.cs`, `rust/crates/plant-planner/src/planner.rs` and `typescript/src/planner/planner.ts`. No public API changes.
- Contract: `docs/designs/planner.md` ("Step Reuse", "The Clobber Check", "Push order", "Pseudocode", "Performance Controls", "Search Observation"), and amendment notes on ADR-0014 and ADR-0019.
- Tests: `corpus/Soundness/doomed-regress-stops-early.json`, `fixtures/search-trace/doomed-regress-stops-early.json` over the same world, and unit tests in each port. No existing expectation is expected to move.
- Tools: the visualizer shows fewer rejections. Its code does not change.
- Solve rate (ADR-0018): no solved goal can be gained or lost under an iteration limit, because the nodes are the same. No baseline exists yet to compare with.
- Release: a fix in all three packages, with no breaking API change.
- Order: this change lands before groups 3 to 6 of `solve-rate-yardstick`, on its own branch from `main`.

## Out of Scope

- A bound on candidates examined. The walk can still be wide where many branches are valid, and the created-node limit then applies. A bound can be added later if a world shows the need.
- Stopping early when the plan-length limit rules out every branch of a regress.
- The iteration limit in `fixtures/solve-rate/bounds.json`, which `solve-rate-yardstick` settles.
- Any change to condition selection results, push order, or the completeness boundary.
