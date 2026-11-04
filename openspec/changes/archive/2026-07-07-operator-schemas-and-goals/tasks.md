# Tasks: Operator Schemas and Goals

> Formerly `operator-schemas-and-goals`'s implementation plan. All tasks complete. Proposal: [proposal.md](proposal.md); design: [design.md](design.md).
> **Superseded in part by**: `post-port-hardening` (formerly Epic 12) — registration-time validation rules

## Overview

This change adds two peer namespaces (`PlanT.Operators`, `PlanT.Goals`) above `PlanT.States`, plus
the repo's first railway primitive in the root namespace. The sequencing builds value types
before the aggregates that carry them: `Result` and `Cost` first (both are small, dependency-free
foundations), then the `OperatorSchema` record that embeds a cost, then `SchemaSet` — the
proof-carrying validation boundary that needs both `Result` and schemas. `Goal` is independent
of the operator side (it consumes `fact-store`'s `Match` directly) and lands next, so the final task
can exercise everything together through the planner design's firewood domain and extend the
architecture ruleset with the change's two peer namespaces. Every task keeps `dotnet build`,
`dotnet test`, and `dotnet format --verify-no-changes` green against `PlanT.slnx`.

## 1. `Result<TValue, TError>` railway primitive

- [x] 1.1 Implement the minimal readonly struct in the root `PlanT` namespace: `IsSuccess`,
  `Value`/`Error` accessors that throw `InvalidOperationException` on wrong-side access, and
  `Match`. No combinator suite — the design defers monadic helpers until a second consumer
  proves the need. Done: wrong-side access and `Match` dispatch tests pass; the type is
  documented as the shape for expected-failure boundaries going forward.

## 2. `Cost` value type and `ActionCost` hierarchy

- [x] 2.1 Implement `Cost` (readonly record struct; constructor and validating implicit conversion from
  `double` reject negative/NaN/infinite with `ArgumentOutOfRangeException`) and the closed
  `ActionCost` union: `StaticCost(Cost)`, `ComputedCost(Func<Substitution, State, Cost>)`, and
  `Evaluate(bindings, state)` with no consumer-side range checks. Done: construction and
  conversion reject all invalid values, zero is legal, `StaticCost` evaluates to its value,
  `ComputedCost` receives the exact bindings and state passed in, and a host function
  constructing a negative `Cost` throws from within the function.

## 3. `OperatorSchema` record and standardize-apart

_Depends on: 2_

- [x] 3.1 Implement `OperatorSchema` (name, parameters, preconditions, add list, delete list, cost
  defaulting to `StaticCost(1)`) with shape contracts only (`ArgumentException` for
  empty name / null lists), and `StandardizeApart()` renaming parameters, preconditions, and
  both effect lists coherently through one `unification-engine` `Renaming` instance, transferring `Cost`
  untouched. Done: within-copy variable sharing is preserved across preconditions and effects,
  two copies share no variables, the original is unchanged, and re-standardization keeps
  display names readable.

## 4. `SchemaSet` — the validated registration boundary

_Depends on: 1, 3_

- [x] 4.1 Implement `SchemaValidationError` (schema name, kind, offending symbol, message ending in a
  concrete fix), `SchemaValidationErrors`, and `SchemaSet.Create` returning
  `Result<SchemaSet, SchemaValidationErrors>` — collecting **every** finding across
  `UnboundEffectVariable`, `DuplicateSchemaSignature` (name + arity; arity overloads legal),
  and `UnusedParameter` — plus the `this[string name, int arity]` indexer. Done: the validation
  matrix passes (per rule: passing schema, failing schema, and assertions on kind, schema name,
  offending symbol, and fix text), a multi-error input returns all findings in one result, and
  a valid set round-trips through the indexer including same-name/different-arity pairs.

## 5. `Goal` and satisfaction checking

- [x] 5.1 Implement `Goal.Of(params Fact[])` and the conjunctive query: `Satisfy(State)` lazily
  enumerating every solution via a backtracking left-to-right fold over `State.Match` with the
  substitution threaded condition to condition, and `IsSatisfiedBy(state, out bindings)` taking
  the first. An empty goal is trivially satisfied with empty bindings. Done: ground-goal
  membership, existential binding returned to the caller, shared variables forced consistent
  across conditions (`log(?x) ∧ felled(?x)` with only `log(oak3)`/`felled(birch7)` fails),
  multiple solutions enumerated exactly and lazily, and unsatisfied goals yield an empty
  enumeration.

## 6. Firewood integration fixture and layering rules

_Depends on: 4, 5_

- [x] 6.1 Build the planner design's firewood domain (GetAxe / ChopLog / MakeFirewood with the worked
  trace's facts and costs) as a shared test fixture: register it through `SchemaSet.Create`,
  goal-check it against its fact set, standardize schemas apart, and evaluate both cost forms —
  the fixture `regressive-planner`'s planner tests will grow from. Extend the ArchUnitNET layer table with
  `PlanT.Operators` and `PlanT.Goals` as a **peer tier** above `PlanT.States`: each may depend
  on `PlanT.Terms`, `PlanT.Unification`, `PlanT.States`, and root `PlanT` only — and not on
  each other. Done: the fixture round-trips end to end and the extended layering rules pass
  (with the one-time test-the-test violation check).

## Notes

- Tasks 1.1, 2.1, and 5.1 have no in-change dependencies on each other — `Goal` deliberately consumes
  only `fact-store`'s surface — so the plan parallelizes along two tracks (operators: 2→3→4; goals:
  5) that meet in task 6.
- The architecture layer table (established in `unification-engine`, extended per change) needs its first
  **peer tier** here: `PlanT.Operators` and `PlanT.Goals` sit at the same rank and must be
  mutually independent, so the table's shape becomes tiers-of-namespaces rather than a flat
  ordered list. Root-namespace `PlanT` (`Result`) is depend-on-able from every tier.
- Two of the change's registration criteria have **no validation code or tests by design**:
  nested terms and negative static costs are unrepresentable (`unification-engine`'s term model, task 2's
  `Cost`). The design records this traceability; the plan inherits it — do not add dead checks.
- `ComputedCost` failures are the host's exceptions surfacing through `Evaluate` — the planner
  (`regressive-planner`) must not catch them; that boundary decision is resolved in the design's Open
  Questions and is not renegotiable at implementation time.
