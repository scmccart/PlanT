# Epic 02 — Fact Store and Immutable State: Implementation Plan

> **Epic**: [`docs/epics/02-fact-store.md`](../epics/02-fact-store.md)
> **Design**: [`docs/designs/02-fact-store-design.md`](../designs/02-fact-store-design.md)
> **Status**: Implemented
> **Superseded in part by**: [Epic 13 — Cross-Language Equality and Rendering Parity](13-cross-language-equality-and-rendering-parity-plan.md) — `QueryMatch.Bindings` equality

---

## Overview

All work lands in the `PlanT.States` namespace of the existing `PlanT` assembly on top of Epic
01's types — no new projects or packages. The sequencing follows the design's own structure: the
state *value* first (representation, construction, transitions on the functor index), then its
value semantics (equality is subtle enough — cached order-independent hash, ordering excluded —
to be its own slice), then the query engine over that representation, then the two-level
ordering that decorates queries, and finally the cross-cutting guarantees (concurrency smoke
test, ArchUnitNET layering extension). Every task keeps `dotnet build`, `dotnet test`, and
`dotnet format --verify-no-changes` green against `PlanT.slnx`.

---

## Task List

- [x] **Task 1: State representation, construction, and transitions**
  Implement `State` backed by `ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>>`
  with the internal `FunctorKey(Functor, Arity)` record struct: `Empty`, `From`, `Add`,
  `Remove`, `Apply(deletes, adds)` with deletes-then-adds order, `Contains`, `Count`, and
  `Facts`. All admission points accept `GroundFact` (groundness is compile-time — no runtime
  checks); redundant deletes/adds are silent no-ops. Done: transition tests pass against the
  naive set-arithmetic oracle, every derivation leaves the original state observably unchanged,
  a fact in both `Apply` lists ends up present, and untouched functor buckets are shared by
  reference between parent and derived states.

- [x] **Task 2: State value semantics**
  Implement `IEquatable<State>` structural equality: states are equal iff their fact sets are
  equal, with an order-independent hash computed once at construction and `Equals`
  short-circuiting on count and hash before the O(n) set comparison. The default ordering (Task
  4 adds it; the field lands here) is excluded from equality and hashing. Done: states built via
  different construction orders and derivation paths compare equal with equal hashes, differing
  states do not, and equality never throws.
  Depends on: Task 1

- [x] **Task 3: Indexed pattern queries**
  Implement `QueryMatch(GroundFact, Substitution)` and `State.Match(pattern, substitution)`:
  apply the input substitution to the pattern, take the ground fast path (membership check,
  substitution unchanged) when it resolves ground, otherwise lazily yield a `QueryMatch` per
  same-bucket candidate that unifies, extending the caller's substitution. Expose an internal
  candidates-enumerated counter (via `InternalsVisibleTo` to `PlanT.Tests`) for index-discipline
  assertions. Done: multi-match enumeration with correct bindings, conjunctive consistency
  (bindings from one match constrain the next query), ground present/absent fast path, absent
  functor/arity yields nothing without work, laziness verified by first-match consumption, and
  the index test proves only the same-functor/arity bucket is touched.
  Depends on: Task 1

- [x] **Task 4: Two-level candidate ordering**
  Implement the ordering decisions: `defaultOrdering` on `From`, `WithDefaultOrdering(null
  clears)`, inheritance of the default through `Add`/`Remove`/`Apply` derivations, and the
  per-call `IComparer<GroundFact>?` on `Match` that wins over the default (`null` falls back).
  Ordering sorts the candidate bucket before unification and cannot change the result set.
  Done: a reversing comparer reverses yield order but yields the identical match set, default
  vs. override precedence is tested, the default survives derivations, ordering plays no part
  in equality, and no comparer is invoked on the ground fast path.
  Depends on: Task 2, Task 3

- [x] **Task 5: Concurrency smoke test and layering rules**
  Add the parallel query/derive smoke test documenting the share-without-locking guarantee
  (many threads querying and deriving from shared states with consistent results), and extend
  the ArchUnitNET ruleset in `PlanT.ArchitectureTests`: `PlanT.States` may depend on
  `PlanT.Terms`/`PlanT.Unification` only, and nothing in Epic 01's namespaces may reference
  `PlanT.States` back. Done: both suites green; the layering rule fails on an artificial
  forward reference.
  Depends on: Task 3, Task 4

---

## Notes

- The design deliberately ships **no failure track** in this layer (design decision 7): the API
  is total over proof-carrying types. If an implementation pressure appears to add a
  `Result`-shaped store API, that is a design change, not a plan-level call.
- The structural-sharing assertion in Task 1 (bucket shared by reference) is observable via
  `ReferenceEquals` on the internal buckets through `InternalsVisibleTo` — the same hook Task 3
  uses for the index-discipline counter; land the `InternalsVisibleTo` attribute in Task 1.
- Memory/perf characteristics (derivation cost, index selectivity) are **not** acceptance
  criteria here — Epic 09 owns benchmarking; this plan only proves functional behavior.
- Epic 03's `Goal.Satisfy` and cost functions consume `State` and `Match` exactly as shaped
  here; the worked firewood fixture arrives with Epic 03's plan, not this one.
