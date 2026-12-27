# Proposal

**Status:** Approved on 2026-12-26.

## Why

The same problem can return different plans in different runs. When a host supplies no candidate ordering, the planner tries a condition's matching facts in whatever order the fact store yields them, and that order is a hash order in Rust and .NET (seeded for each set in Rust, and once per process in .NET) and the order facts were added in TypeScript. The December 2026 audit (`docs/investigations/2026-12-planner-audit/determinism.md`) measured the effect on the Rust port: 52% of solved generated worlds returned different steps across runs, and under an iteration cap a six-fact world succeeded in 18 of 30 processes and failed in 12. The three ports can also disagree with each other.

Four specs already promise the same result for the same inputs (`rust-implementation`, `typescript-implementation`, `regressive-planning` "No constraint, no change", `search-observation` "Implementations report the same events"). The gap was recorded as follow-up scope on 2026-09-24 and never taken up. It has to be closed before any measurement of the planner can be trusted, because a result decided by a bound is not repeatable today.

## What Changes

- The planner tries a condition's matching facts in a specified order: the host's candidate ordering first, then the canonical condition order for facts the host ranks equal. With no host ordering, the canonical order is the whole order.
- A planning result becomes a function of the fact set, not of how the state was built: plan steps, total cost, failure kind, nodes expanded, and closest goal set are the same in every run, every process, and every implementation.
- The design's "Push order" step 2 stops saying "in store order", a phrase the design never defined, and states the order above.
- The fact store keeps its contract. A query without an ordering still promises no order, and the fact-store spec now says so.
- New corpus scenarios pin the two smallest worlds the audit found, each with a twin whose facts are written in the other order, including one whose success under an iteration cap used to flip.
- Every search-trace fixture must also hold when planned with no candidate ordering, and one new fixture has a condition with many matching facts written out of canonical order.

Behaviour that changes for hosts: where several facts match a condition and the host gave no ordering, the planner now always picks by canonical order. A TypeScript host that relied on the order it added facts to steer that choice must supply a candidate ordering instead.

One public addition, found while applying the change (2026-12-26): a state's default ordering becomes readable. The planner must break that ordering's ties as it breaks a per-call ordering's, and in Rust and TypeScript it could not read the default at all. Rust and TypeScript each gain a read accessor on the state. .NET already has one inside its assembly and its public API does not change. No other public type changes in any port.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: adds the order in which resolve candidates are tried and the guarantee that results do not depend on how the state was built.
- `fact-store`: adds a statement that a query without an ordering promises no enumeration order.
- `scenario-corpus`: adds the scenarios that pin the result across fact order.
- `search-observation`: adds the requirement that the shared trace fixtures hold with no candidate ordering.

## Impact

- Code: the resolve move in `rust/crates/plant-planner/src/planner.rs`, `dotnet/src/PlanT/Planning/`, and `typescript/src/planner/`. Each already has the canonical comparison. The fact stores keep their behaviour and data structures; in Rust and TypeScript the state gains a read accessor for its default ordering.
- Contract: `docs/designs/planner.md` ("Push order", "Heuristic and Ordering" candidate-ordering bullet), `corpus/FORMAT.md` (the default ordering is now canonical, so ordering 1 of the eleven equals ordering 2; the note that Rust's default is hash-ordered goes), `fixtures/search-trace/README.md`.
- Tests: new corpus scenarios, one new trace fixture, the trace runners in all three ports, and unit tests per port for the resolve order: no ordering, an ordering that ranks facts equal, an ordering that decides, a state default ordering, and a state built many times.
- Pinned results: the audit planned every corpus scenario under 42 bucket orders. Every `nodesExpanded` pin held, the 22 scenarios that assert `steps` have no condition with more than one matching fact, and the trace fixtures were recorded under canonical ascending order. No existing expectation is expected to move; a task confirms it.
- Performance: a sort of the matching facts on each resolve with more than one match. Benchmarks are rerun against the reference.
- Release: a fix in all three packages. It touches the shared corpus and fixtures, so ADR-0007 releases all three together.
- ADRs: relies on ADR-0004 (one behaviour across ports), ADR-0006 (comparisons that do not depend on rendering), and ADR-0008 and ADR-0009 (the push order this completes). No ADR is extended or superseded, and none is needed: this fills in an order the design left undefined.

## Out of Scope

- Giving the fact store a defined enumeration order. `State` queries without an ordering, the list of all facts, and the first substitution a goal check returns stay unspecified for hosts.
- Dependence on the order schemas are registered in. The design specifies it and it stays.
- Dependence on names. The canonical order compares names, so renaming a constant can change which fact is tried first, and the audit found renaming can change success. That belongs to condition selection (change `revisit-condition-selection`).
- Outcomes decided by a wall-clock timeout or by cancellation. They depend on the clock.
- Any change to which nodes the search can reach.
