# Epic 03 — Operator Schemas and Goals: Implementation Plan

> **Epic**: [`docs/epics/03-operator-schemas-and-goals.md`](../epics/03-operator-schemas-and-goals.md)
> **Design**: [`docs/designs/03-operator-schemas-and-goals-design.md`](../designs/03-operator-schemas-and-goals-design.md)
> **Status**: Implemented
> **Superseded in part by**: [Epic 12 — Post-Port Correctness and Hardening](12-post-port-hardening-plan.md) — registration-time validation rules

---

## Overview

This epic adds two peer namespaces (`PlanT.Operators`, `PlanT.Goals`) above `PlanT.States`, plus
the repo's first railway primitive in the root namespace. The sequencing builds value types
before the aggregates that carry them: `Result` and `Cost` first (both are small, dependency-free
foundations), then the `OperatorSchema` record that embeds a cost, then `SchemaSet` — the
proof-carrying validation boundary that needs both `Result` and schemas. `Goal` is independent
of the operator side (it consumes Epic 02's `Match` directly) and lands next, so the final task
can exercise everything together through the planner design's firewood domain and extend the
architecture ruleset with the epic's two peer namespaces. Every task keeps `dotnet build`,
`dotnet test`, and `dotnet format --verify-no-changes` green against `PlanT.slnx`.

---

## Task List

- [x] **Task 1: `Result<TValue, TError>` railway primitive**
  Implement the minimal readonly struct in the root `PlanT` namespace: `IsSuccess`,
  `Value`/`Error` accessors that throw `InvalidOperationException` on wrong-side access, and
  `Match`. No combinator suite — the design defers monadic helpers until a second consumer
  proves the need. Done: wrong-side access and `Match` dispatch tests pass; the type is
  documented as the shape for expected-failure boundaries going forward.

- [x] **Task 2: `Cost` value type and `ActionCost` hierarchy**
  Implement `Cost` (readonly record struct; constructor and validating implicit conversion from
  `double` reject negative/NaN/infinite with `ArgumentOutOfRangeException`) and the closed
  `ActionCost` union: `StaticCost(Cost)`, `ComputedCost(Func<Substitution, State, Cost>)`, and
  `Evaluate(bindings, state)` with no consumer-side range checks. Done: construction and
  conversion reject all invalid values, zero is legal, `StaticCost` evaluates to its value,
  `ComputedCost` receives the exact bindings and state passed in, and a host function
  constructing a negative `Cost` throws from within the function.

- [x] **Task 3: `OperatorSchema` record and standardize-apart**
  Implement `OperatorSchema` (name, parameters, preconditions, add list, delete list, cost
  defaulting to `StaticCost(1)`) with shape contracts only (`ArgumentException` for
  empty name / null lists), and `StandardizeApart()` renaming parameters, preconditions, and
  both effect lists coherently through one Epic 01 `Renaming` instance, transferring `Cost`
  untouched. Done: within-copy variable sharing is preserved across preconditions and effects,
  two copies share no variables, the original is unchanged, and re-standardization keeps
  display names readable.
  Depends on: Task 2

- [x] **Task 4: `SchemaSet` — the validated registration boundary**
  Implement `SchemaValidationError` (schema name, kind, offending symbol, message ending in a
  concrete fix), `SchemaValidationErrors`, and `SchemaSet.Create` returning
  `Result<SchemaSet, SchemaValidationErrors>` — collecting **every** finding across
  `UnboundEffectVariable`, `DuplicateSchemaSignature` (name + arity; arity overloads legal),
  and `UnusedParameter` — plus the `this[string name, int arity]` indexer. Done: the validation
  matrix passes (per rule: passing schema, failing schema, and assertions on kind, schema name,
  offending symbol, and fix text), a multi-error input returns all findings in one result, and
  a valid set round-trips through the indexer including same-name/different-arity pairs.
  Depends on: Task 1, Task 3

- [x] **Task 5: `Goal` and satisfaction checking**
  Implement `Goal.Of(params Fact[])` and the conjunctive query: `Satisfy(State)` lazily
  enumerating every solution via a backtracking left-to-right fold over `State.Match` with the
  substitution threaded condition to condition, and `IsSatisfiedBy(state, out bindings)` taking
  the first. An empty goal is trivially satisfied with empty bindings. Done: ground-goal
  membership, existential binding returned to the caller, shared variables forced consistent
  across conditions (`log(?x) ∧ felled(?x)` with only `log(oak3)`/`felled(birch7)` fails),
  multiple solutions enumerated exactly and lazily, and unsatisfied goals yield an empty
  enumeration.

- [x] **Task 6: Firewood integration fixture and layering rules**
  Build the planner design's firewood domain (GetAxe / ChopLog / MakeFirewood with the worked
  trace's facts and costs) as a shared test fixture: register it through `SchemaSet.Create`,
  goal-check it against its fact set, standardize schemas apart, and evaluate both cost forms —
  the fixture Epic 04's planner tests will grow from. Extend the ArchUnitNET layer table with
  `PlanT.Operators` and `PlanT.Goals` as a **peer tier** above `PlanT.States`: each may depend
  on `PlanT.Terms`, `PlanT.Unification`, `PlanT.States`, and root `PlanT` only — and not on
  each other. Done: the fixture round-trips end to end and the extended layering rules pass
  (with the one-time test-the-test violation check).
  Depends on: Task 4, Task 5

---

## Notes

- Tasks 1, 2, and 5 have no in-epic dependencies on each other — `Goal` deliberately consumes
  only Epic 02's surface — so the plan parallelizes along two tracks (operators: 2→3→4; goals:
  5) that meet in Task 6.
- The architecture layer table (established in Epic 01, extended per epic) needs its first
  **peer tier** here: `PlanT.Operators` and `PlanT.Goals` sit at the same rank and must be
  mutually independent, so the table's shape becomes tiers-of-namespaces rather than a flat
  ordered list. Root-namespace `PlanT` (`Result`) is depend-on-able from every tier.
- Two of the epic's registration criteria have **no validation code or tests by design**:
  nested terms and negative static costs are unrepresentable (Epic 01's term model, Task 2's
  `Cost`). The design records this traceability; the plan inherits it — do not add dead checks.
- `ComputedCost` failures are the host's exceptions surfacing through `Evaluate` — the planner
  (Epic 04) must not catch them; that boundary decision is resolved in the design's Open
  Questions and is not renegotiable at implementation time.
