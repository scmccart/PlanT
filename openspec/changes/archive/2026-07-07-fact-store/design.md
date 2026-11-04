# Design: Fact Store and Immutable State

> Formerly `fact-store`'s technical design. Archived as Implemented (2026-07-07). Written 2026-07-04.
> **Superseded in part by**: `cross-language-equality-and-rendering-parity` (formerly Epic 13) — `QueryMatch.Bindings` equality

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation.

## Goals

- An immutable `State`: a set of ground facts under the closed-world assumption, with value
  semantics (structural equality per the repo's terms/states/plans-are-values rule). Groundness
  is guaranteed by the type system — states admit `GroundFact` only, so the epic's "a fact
  containing variables is rejected" holds at compile time.
- Transitions as set arithmetic — `Apply(deletes, adds)` = `(state − deletes) ∪ adds` — where
  deriving a state shares structure with its parent, discarding one is free, and everything is
  safe to share across threads without locking.
- Pattern queries answered by unification against a **functor/arity index**, never a full scan,
  yielding each matching fact with the bindings that make it match.
- Queries that extend a caller-supplied substitution, so conjunctive conditions accumulate
  consistent bindings (the primitive `operator-schemas-and-goals`'s goal satisfaction and `regressive-planner`'s resolve move are
  built on).
- Host-controlled candidate ordering that affects only enumeration order, never the result set.

## Non-Goals

- Conjunction solving (matching a *set* of patterns) — that is `Goal.Satisfy` in `operator-schemas-and-goals`,
  built on this epic's single-pattern primitive.
- Pattern-based retraction ("remove everything matching `mature(?t)`") — deletes are ground,
  because operator effects are ground by the time they are applied.
- Persistence and durable storage — `persistent-storage`.
- Negation, derived/inferred facts, or any query form beyond closed-world pattern matching.
- First-argument indexing — the functor/arity index satisfies the epic; finer indexing is an
  `benchmarking-and-performance` (benchmarking) question with data in hand.

---

## Architecture Overview

Second layer of the ADR-0001 stack: depends on the unification engine (`unification-engine`) and nothing else.
The store *is* the state — there is no separate mutable database object; hosts hold `State`
values, derive new ones, and query whichever value they hold.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `src/PlanT/` — `PlanT.States` namespace (new) | `State`, `QueryMatch`, internal `FunctorKey` index. Uses `PlanT.Terms` + `PlanT.Unification` only. |
| `tests/PlanT.Tests/` | Unit tests for transitions, queries, ordering. |
| `tests/PlanT.ArchitectureTests/` | The ArchUnitNET layering ruleset extends to `PlanT.States`. |

Cross-cutting: no new package dependencies — `System.Collections.Immutable` is in-box on .NET 10.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Namespace | Purpose |
|------|------|-----------|---------|
| `State` | sealed class, immutable value | `PlanT.States` | Fact set + functor index; construction, transitions, membership, queries. |
| `QueryMatch` | readonly record struct | `PlanT.States` | One query answer: the matched fact and the extended substitution. |
| `FunctorKey` | readonly record struct (internal) | `PlanT.States` | `(string Functor, int Arity)` index key. |

### Type sketch

```csharp
public sealed class State : IEquatable<State>
{
    public static State Empty { get; }
    public static State From(IEnumerable<GroundFact> facts,
                             IComparer<GroundFact>? defaultOrdering = null);

    public State WithDefaultOrdering(IComparer<GroundFact>? ordering);  // null clears it

    public State Add(GroundFact fact);                           // no-op if already present
    public State Remove(GroundFact fact);                        // no-op if absent
    public State Apply(IEnumerable<GroundFact> deletes, IEnumerable<GroundFact> adds);
                                                                 // (this − deletes) ∪ adds

    public bool Contains(GroundFact fact);
    public int Count { get; }
    public IEnumerable<GroundFact> Facts { get; }

    public IEnumerable<QueryMatch> Match(
        Fact pattern,                        // patterns may of course carry variables
        Substitution substitution,
        IComparer<GroundFact>? ordering = null);  // null ⇒ the state's default ordering, if any
}

public readonly record struct QueryMatch(GroundFact Fact, Substitution Bindings);
```

### Design decisions

1. **Representation**: `ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>>`. Structural
   sharing between successive states comes directly from the immutable collections — `Apply`
   touches only the buckets named by the deletes/adds; every other bucket is shared by reference.
   Thread safety is by construction: no mutation exists to lock against.

2. **`Apply` order is deletes-then-adds**, exactly the planner design's
   `result = (state − deleteList) ∪ addList`. A fact appearing in both lists is therefore present
   in the result. Deleting an absent fact or adding a present one is a silent no-op (set
   semantics — see Open Question 1).

3. **Groundness is unrepresentable, not checked** (per
   [Make Illegal States Unrepresentable](../../../../docs/reference/make-illegal-states-unrepresentable.md)).
   Every entry point that can put a fact into a state (`From`, `Add`, and both lists of `Apply`)
   accepts `GroundFact` — `unification-engine`'s by-construction-ground type — so the epic's "a fact
   containing variables is rejected with a clear error" is a compile error, and the store
   performs **zero** runtime groundness checks. Callers holding a `Fact` that became ground via
   substitution convert once through `Fact.TryGround` (the parse-don't-validate boundary); the
   planner grounds effects exactly this way before application, and `operator-schemas-and-goals` validation guarantees
   effect variables are bindable.

4. **`Match` algorithm**:
   1. Apply the input substitution to the pattern (a condition like `near(agent, ?tree)` may be
      partially or fully ground already under accumulated bindings).
   2. **Ground fast path**: if the resolved pattern is ground, the closed-world answer is a
      membership check — yield a single `QueryMatch` with the substitution unchanged if present,
      nothing if absent.
   3. Otherwise look up the `(functor, arity)` bucket — a missing bucket means zero candidates and
      zero work — order the candidates if an ordering was supplied, and lazily yield
      `QueryMatch(fact, θ′)` for each candidate where `Unifier.Unify(pattern, fact, θ)` succeeds.

   Enumeration is lazy (`yield return`) end to end: a caller that takes the first match — the
   common case when host ordering has put the best candidate first — pays for one unification,
   not the bucket.

5. **Ordering is two-level**: a store-level **default ordering** (set at `From` or via
   `WithDefaultOrdering`, inherited by every state derived through `Add`/`Remove`/`Apply`) plus a
   per-call `IComparer<GroundFact>?` override on `Match` — a non-null argument wins over the
   default; `null` means "use the default, if any". Hosts set a domain-wide preference (e.g.
   nearest-first) once, while the planner can still impose query-specific ordering from search
   context. `IComparer<GroundFact>` composes with `Comparer<GroundFact>.Create(...)` lambdas. Whichever comparer
   applies sorts the candidate bucket before unification (O(k log k) on bucket size k) and
   provably cannot change the result set — the same candidates flow through the same unification
   either way. To run one query deliberately unordered on a state that has a default, query a
   `WithDefaultOrdering(null)` derivation.

6. **Structural equality** (required by the repo's values rule): two states are equal iff their
   fact sets are equal — the default ordering is query configuration, not state, and is
   **excluded from equality and hashing**.

7. **No failure track — deliberately.** Nothing in this API returns `Result`, and that is the
   railway discipline applied, not skipped: ROP puts expected failures on a failure track, and
   after decisions 2–3 this layer has **no expected failures left to carry**. Transitions are
   total functions (set arithmetic is defined for every input; redundant deletes/adds are
   no-ops by resolved decision), membership is a `bool`, and an unmatched query's empty
   enumeration *is* the closed-world "no" as a value. This is the composition rule from the
   [Make Illegal States Unrepresentable](../../../../docs/reference/make-illegal-states-unrepresentable.md)
   reference (§ Relation to FCIS and ROP): the failure track exists only at construction
   boundaries where weak values are parsed into strong ones — for this layer that boundary is
   `Fact.TryGround` (`unification-engine`) and, upstream of it, `SchemaSet.Create` (`operator-schemas-and-goals`); past them, the
   store's signatures take proof-carrying types and stay clean. If a genuinely fallible store
   operation ever appears (`persistent-storage`'s persistence is the likely candidate), *that* API gets the
   `Result` shape. `GetHashCode` is an order-independent combine over fact hashes, computed
   once at construction (facts are immutable, so it never invalidates); `Equals` short-circuits on
   count and hash before the O(n) set comparison.

---

## Data Flow / Sequence

### Use Case: Create, transition, and keep the original

1. `var s0 = State.From([mature(oak3), mature(birch7), axeAvailable])`.
2. Host (or plan simulation) applies `ChopLog(oak3)` effects:
   `var s1 = s0.Apply(deletes: [mature(oak3)], adds: [log(oak3), felled(oak3)])`.
3. `s0` still contains `mature(oak3)`; `s1` does not. The `mature/1` bucket was copied-with-removal;
   all other buckets are shared between `s0` and `s1`. Discarding `s1` is garbage collection, i.e.
   backtracking costs nothing.

### Use Case: Pattern query with accumulated bindings

1. Planner resolves condition `mature(?tree)` against `s0` with current `θ`:
   `s0.Match(mature(?tree), θ, nearestFirst)`.
2. The `mature/1` bucket — two facts, not the whole store — is sorted nearest-first and unified
   candidate by candidate; each success yields `QueryMatch(fact, θ′)`.
3. A follow-up condition `near(agent, ?tree)` is matched with `θ′` as input: `?tree` is now bound,
   so the resolved pattern is ground and the query collapses to the membership fast path.

### Use Case: Closed-world check

1. `s0.Match(hasAxe, θ)` where `hasAxe` is ground under `θ`.
2. Absent from the store ⇒ empty enumeration: absent means false. No error, no null — an empty
   result *is* the closed-world "no".

---

## Error Handling Strategy

- **New error cases**: none as values — see design decision 7: this layer's API is total, so the
  railway has no failure track here. An unmatched query is an empty enumeration (expected
  outcome), not an error.
- **Error production boundaries**: essentially none — groundness violations are compile errors
  (admission points accept only `GroundFact`), leaving `ArgumentNullException` for null arguments
  as the only throw. `Match`, `Contains`, and equality never throw for constructed values.
- **User-visible failures**: none at runtime. The epic's "rejected with a clear error" criterion
  for non-ground facts is met by the type system: the clearest error is the one the compiler
  gives before the program runs.

---

## Testing Approach

- **Unit tests** (pure layer, no fakes):
  - **Transitions**: `Apply` matches `(state − deletes) ∪ adds` computed naively over the fact
    enumeration; original state unchanged after every derivation; delete-absent and add-present
    no-ops; fact in both lists ends up present; `Empty` + `From` round-trips.
  - **Groundness**: nothing to test at runtime — a compile-should-fail snippet is documented in
    the test source as a comment (passing a `Fact` pattern to `Add` does not compile), and
    `TryGround`-then-`Apply` round-trips a substituted effect into a state.
  - **Queries**: pattern with multiple matches yields every match with correct bindings; input
    substitution is extended, not replaced (conjunctive consistency: binding `?tree` in match 1
    constrains match 2); ground-pattern membership fast path (present/absent); functor present
    with different arity yields nothing; laziness (first-match consumption unifies only until the
    first success — asserted via an ordering comparer that counts comparisons/candidates).
  - **Index discipline**: `Match` touches only the same-functor/arity bucket — asserted with an
    internal candidates-enumerated counter exposed to the test assembly via `InternalsVisibleTo`,
    on a store where other functors dominate.
  - **Ordering**: a reversing comparer reverses yield order but yields the identical match *set*;
    store default ordering is applied when no per-call comparer is given; a per-call comparer
    wins over the default; the default survives `Add`/`Remove`/`Apply` derivations;
    `WithDefaultOrdering(null)` clears it; ordering plays no part in state equality; no comparer
    means no comparer calls on the fast path.
  - **Value semantics**: states with the same facts via different construction orders/paths are
    equal with equal hashes; differing states are not.
  - **Concurrency smoke test**: many threads querying and deriving from shared states produce
    consistent results (nothing to synchronize, but the test documents the guarantee).
- **Architecture/convention tests** (`PlanT.ArchitectureTests`, ArchUnitNET.xUnit): extend the `unification-engine`
  layering ruleset — `PlanT.States` may depend on `PlanT.Terms`/`PlanT.Unification` only.

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **No-op vs. error for redundant transitions**? | Resolved — **silent no-op**, pure set semantics; no strictness knob. |
| 2 | **Ordering API shape**? | Resolved — **both levels**: store default ordering (set at construction or `WithDefaultOrdering`, inherited by derived states) with per-call `IComparer<GroundFact>?` override on `Match`. |
