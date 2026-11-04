# Design: Regressive Planner

> Formerly `regressive-planner`'s technical design. Archived as Implemented (2026-07-07). Written 2026-07-06.
> **Superseded in part by**: `regression-completeness-step-reuse` (formerly Epic 14) — decision 4's clobber-check inputs and decision 5's condition selection
> **Superseded in part by**: `complete-clobber-check-disequality-constraints` (formerly Epic 16) — decision 4, the clobber check

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation.

## Goals

- Lifted backward (regressive) A\* over goal sets, exactly as specified in the
  [planner design](../../../../docs/designs/planner.md): resolve and regress moves, accumulated substitutions,
  prepend-to-plan execution ordering, per-action costs feeding `g`.
- The clobber check: a regress branch is pruned when any delete effect of the candidate operator
  unifies with any condition the plan still depends on — sound by construction, conservative by
  decision.
- Plans as ground values: a returned plan is a sequence of fully instantiated operator steps
  (name + constant arguments + ground preconditions/effects) with a total cost.
- The documented default heuristic (count of open conditions unsatisfiable in the initial state)
  and condition selection (fewest-candidates-first), with the heuristic pluggable by the host.
- Per-invocation performance bounds — max iterations, wall-clock timeout, max plan length —
  plus cooperative cancellation, where exceeding a bound (or a cancelled token) returns a
  failure **value** carrying diagnostics (nodes expanded, elapsed time, closest goal set
  reached, which bound tripped), never an exception.
- Exhausted search (no plan within bounds) reported distinctly from a tripped bound.
- No shared mutable state between planning invocations: concurrent calls are safe, and results
  are deterministic given the same inputs and orderings.

## Non-Goals

- Plan rendering, simulation, and validation — `plan-values-and-execution-support` (this epic delivers the `Plan` value those
  helpers hang off, but only enumeration and cost).
- Disequality constraints in the clobber check, planning-graph heuristics, STRIPS extensions,
  multi-agent — all deferred by ADR-0001 / the planner design's Deferred list; each needs an ADR.
- Duplicate-node detection (a closed set). Regression over goal sets with substitutions has no
  cheap identity test; the planner design's pseudocode is tree search bounded by the performance
  controls. Revisit only with `benchmarking-and-performance` profiling evidence.
- Goal selection and utility arbitration — the host decides *which* goal (GOAP layering).

---

## Architecture Overview

Fourth layer. The planner depends on everything below it and nothing depends on the planner —
the top of the ADR-0001 layering: Unification ← States ← Operators/Goals ← Plans ← Planning.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `src/PlanT/` — `PlanT.Plans` namespace (new) | `Plan`, `PlanStep` — the ground plan value. `plan-values-and-execution-support` adds simulate/validate/rendering here. |
| `src/PlanT/` — `PlanT.Planning` namespace (new) | `Planner`, `PlannerOptions`, `PlanningHeuristic`, `PlanningSuccess`, `PlanningFailure`, `PlanningDiagnostics`, internal search node machinery. |
| `tests/PlanT.Tests/` | Search behavior, clobber matrix, bounds, concurrency, determinism; grows the existing `FirewoodDomain` fixture. |
| `tests/PlanT.ArchitectureTests/` | Layering ruleset extends to `PlanT.Plans` and `PlanT.Planning`. |

Cross-cutting: still zero package dependencies. The search loop is pure computation over
immutable values (functional core); wall-clock measurement goes through `TimeProvider` so even
the timeout is testable without real time.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Namespace | Purpose |
|------|------|-----------|---------|
| `PlanStep` | sealed record | `PlanT.Plans` | One ground operator instance: schema name, constant arguments, ground preconditions/add/delete lists, evaluated cost. |
| `Plan` | sealed record | `PlanT.Plans` | Ordered steps + the goal it achieves + total cost. Immutable, structural equality. |
| `Planner` | static class | `PlanT.Planning` | `Plan(initialState, schemas, goal, options)` — the single entry point. |
| `PlannerOptions` | sealed record | `PlanT.Planning` | Bounds, heuristic, candidate ordering, `TimeProvider`. |
| `PlanningHeuristic` | delegate | `PlanT.Planning` | `(openConditions, bindings, initialState) → double`; pluggable strategy. |
| `Heuristics` | static class | `PlanT.Planning` | The documented default: `UnsatisfiedConditionCount`. |
| `PlanningSuccess` | sealed record | `PlanT.Planning` | `Plan` + `PlanningDiagnostics` — success also reports search effort (`benchmarking-and-performance` needs it). |
| `PlanningFailure` | sealed record | `PlanT.Planning` | Failure kind + diagnostics. |
| `PlanningFailureKind` | enum | `PlanT.Planning` | `SearchExhausted`, `IterationLimitReached`, `TimeoutReached`, `Cancelled`. |
| `PlanningDiagnostics` | sealed record | `PlanT.Planning` | Nodes expanded, elapsed, closest goal set reached, best partial plan length, whether the length bound pruned. |

### Type sketches

```csharp
// PlanT.Plans
public sealed record PlanStep
{
    public string SchemaName { get; }
    public ImmutableArray<Constant> Arguments { get; }        // parameter bindings, schema order
    public ImmutableArray<GroundFact> Preconditions { get; }  // ground under the final θ
    public ImmutableArray<GroundFact> AddList { get; }
    public ImmutableArray<GroundFact> DeleteList { get; }
    public Cost Cost { get; }
    public override string ToString();                        // "ChopLog(oak3)"
}

public sealed record Plan
{
    public ImmutableArray<PlanStep> Steps { get; }            // execution order
    public Goal Goal { get; }                                 // the goal this plan achieves
    public Cost TotalCost { get; }
    public bool IsEmpty { get; }                              // goal already satisfied
}

// PlanT.Planning
public static class Planner
{
    public static Result<PlanningSuccess, PlanningFailure> Plan(
        State initialState, SchemaSet schemas, Goal goal, PlannerOptions? options = null,
        CancellationToken cancellationToken = default);
}

public sealed record PlannerOptions
{
    public int? MaxIterations { get; init; } = 20_000;        // safety backstop; null = unbounded
    public TimeSpan? Timeout { get; init; }                   // null = unbounded
    public int? MaxPlanLength { get; init; }                  // null = unbounded
    public PlanningHeuristic Heuristic { get; init; } = Heuristics.UnsatisfiedConditionCount;
    public IComparer<GroundFact>? CandidateOrdering { get; init; }  // null → state's default
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}

public delegate double PlanningHeuristic(
    IReadOnlyCollection<Fact> openConditions, Substitution bindings, State initialState);

public sealed record PlanningSuccess(Plan Plan, PlanningDiagnostics Diagnostics);

public sealed record PlanningFailure(PlanningFailureKind Kind, PlanningDiagnostics Diagnostics);

public sealed record PlanningDiagnostics
{
    public int NodesExpanded { get; }
    public TimeSpan Elapsed { get; }
    public ImmutableArray<Fact> ClosestGoalSet { get; }   // open set of the best node seen (lowest h, then lowest f)
    public int ClosestPartialPlanLength { get; }
    public bool PlanLengthBoundPruned { get; }            // exhaustion may be an artifact of the cap
}
```

The internal search node mirrors the planner design exactly and never escapes the planner:

```csharp
internal sealed record SearchNode(
    ImmutableList<Fact> Open,          // conditions not yet accounted for
    ImmutableList<Fact> Protected,     // conditions resolved against s0
    Substitution Theta,
    ImmutableList<PendingStep> Plan,   // execution order (steps prepended)
    double G,
    long Sequence);                    // FIFO tie-break for determinism
```

### Design decisions

1. **`Planner` is a static pure function; concurrency and determinism fall out.** All search
   state (priority queue, node counter, stopwatch start) is local to one call — the functional
   core has no fields to share, so "multiple planner instances run concurrently" is satisfied by
   construction rather than by locking. The only process-global state touched is `unification-engine`'s atomic
   variable-generation counter (already thread-safe). Determinism: `PriorityQueue` ties are broken
   by node insertion sequence, candidate facts arrive in the host-controlled order from
   `State.Match`, and schemas are tried in `SchemaSet` registration order — same inputs, same plan.

2. **The success value is `PlanningSuccess(Plan, Diagnostics)`, not a bare `Plan`.** The epic's
   stories put diagnostics on failure, but `benchmarking-and-performance` requires nodes-expanded per *successful*
   problem in machine-readable form, and retrofitting it later would break the signature. Keeping
   diagnostics beside the plan — not on it — keeps `Plan` a pure domain value whose structural
   equality means "same steps, same goal, same cost", untainted by how hard the search worked.

3. **Failure is `Result<_, PlanningFailure>` with a four-kind enum, reusing the `operator-schemas-and-goals`
   railway primitive** (`Result` gets its anticipated second consumer). `SearchExhausted` means
   the open list emptied: no plan exists *within the given bounds* — reported distinctly from
   `IterationLimitReached`/`TimeoutReached` per the epic. Because `MaxPlanLength` prunes branches
   rather than aborting the call, it cannot "trip" by itself; instead `Diagnostics.PlanLengthBoundPruned`
   records whether any branch was cut by it, so the host can tell "provably no plan" from
   "no plan shorter than the cap". Bounds are checked once per node expansion, so `MaxIterations`
   and `Timeout` are honored within one expansion's granularity.

   **Cancellation rides the same railway.** `Planner.Plan` accepts a `CancellationToken`,
   polled at the same per-expansion checkpoint as the bounds; a cancelled token exits with
   `PlanningFailureKind.Cancelled` and full diagnostics — it does **not** throw
   `OperationCanceledException`. This deviates from the usual .NET token convention
   deliberately: cancellation here is an expected outcome of a bounded search, exactly like a
   timeout, and hosts get one uniform failure-value exit for every "stopped early" case. The
   deviation is documented on the method.

4. **The two moves and the clobber check follow the planner design's pseudocode verbatim.**
   Resolve: `initialState.Match(condition, θ, ordering)` (the functor index and host candidate
   ordering come from `fact-store`); the condition moves `open → protected`. Regress: for each schema,
   `schema.StandardizeApart()` (`operator-schemas-and-goals`), unify the condition against each add effect, replace it
   in `open` with the operator's preconditions, prepend the pending step, add the evaluated cost
   to `g`. Clobber: each delete effect of the candidate is unified against every condition in
   `(open − c) ∪ protected` under θ′ — **as a test only**; the substitution produced by a clobber
   probe is discarded, never merged into θ′ (merging it would be a silent-wrong-answer bug: the
   probe asks "could these collide", not "bind them"). Any hit prunes the branch. Conservatism is
   restated from the design: unifiable-but-ultimately-distinct bindings are rejected; disequality
   constraints are deferred.

5. **Condition selection is fewest-candidates-first, computed cheaply and documented as
   approximate.** For each open condition, the candidate count is the size of its functor bucket
   in `s0` plus the number of add effects across schemas sharing its functor/arity — an upper
   bound, not an exact match count, chosen because exact counting would run the unifications the
   selection exists to avoid. This strategy is internal and documented; only the *heuristic* is
   pluggable, matching the epic (condition selection is documented, not a host seam).

6. **The default heuristic counts open conditions with no match in `s0`** (a condition "matches"
   when `s0.Match(condition, θ)` yields anything). It is documented as **not admissible** when one
   operator achieves several open conditions at once, hence "near-optimal": with the default
   heuristic, A\* may return a plan up to the heuristic's overestimate away from cheapest. Host
   heuristics receive `(openConditions, θ, s0)` and must be non-negative and pure; the contract is
   documented, not policed — a misbehaving heuristic degrades ordering, never soundness, because
   the clobber check and resolve/regress legality do not depend on `h`.

7. **Computed costs are evaluated at regress time with the accumulated substitution; the reported
   plan re-evaluates them under the final ground bindings.** At the moment an operator is
   instantiated, its parameters may be only partially bound (regression discovers bindings later,
   when preconditions resolve against facts) — so `ComputedCost.Compute` may see unbound
   variables, and its return value guides the search as that node's `g` contribution. When a
   solution node is found, each step's cost is evaluated once more with every variable ground, and
   *those* values become `PlanStep.Cost` and `Plan.TotalCost` — the reported cost is the true cost
   of the returned plan. Documented host guidance: return a lower-bound estimate when parameters
   are unbound (e.g., nearest-possible distance) for the best search ordering. See Open Questions.

8. **Solution extraction asserts groundness as an invariant, not a runtime check.** `operator-schemas-and-goals`'s
   `SchemaSet` validation (bound effect variables, no unused parameters) plus the fact that every
   resolve grounds against ground facts means a solution node's steps walk to constants under θ.
   `TryGround` failure at extraction is therefore a planner bug and throws
   `InvalidOperationException` — it is not a `PlanningFailure`, per make-illegal-states:
   consumers never see a non-ground plan.

9. **Goal-already-satisfied fast path**: before searching, `goal.IsSatisfiedBy(initialState)`
   (`operator-schemas-and-goals`) returns an empty `Plan` (zero steps, cost 0) as success with zero-expansion
   diagnostics — the epic's "provably reaches a satisfying state" holds trivially.

---

## Data Flow / Sequence

### Use Case: Successful planning call (firewood domain)

1. Host: `Planner.Plan(s0, schemas, Goal.Of(hasFirewood), new() { MaxIterations = 1_000 })`.
2. Fast path misses (`hasFirewood` not in `s0`); root node `{open: [hasFirewood], θ: ∅, g: 0}` is pushed.
3. Loop: pop lowest `f = g + h`; select the open condition with fewest candidates; branch on
   resolve (against `s0.Match`) and regress (against standardized-apart add effects, clobber-checked).
4. A node with empty `open` pops: steps are ground under θ (prepending already yielded execution
   order), computed costs re-evaluate ground, `PlanningSuccess` wraps
   `Plan[GetAxe → ChopLog(oak3) → MakeFirewood(oak3)]` with diagnostics.
5. The trace matches the planner design's worked example — that trace becomes a test.

### Use Case: Bound trips

1. Host caps `MaxIterations = 50` on a goal needing a longer search.
2. At expansion 51 the planner stops: `Result` failure, `Kind = IterationLimitReached`,
   diagnostics `{NodesExpanded: 50, Elapsed, ClosestGoalSet: [mature(?tree)], ClosestPartialPlanLength: 2}`.
3. Host inspects `ClosestGoalSet`: one condition from done — raises the budget and replans
   (an under-budgeted goal), versus a `ClosestGoalSet` as large as the original goal (likely unsolvable).

### Use Case: Unsolvable goal

1. Goal names a functor no schema adds and `s0` lacks: every branch dies, open list empties.
2. Failure `Kind = SearchExhausted`, `PlanLengthBoundPruned = false` — provably no plan under
   these schemas; the host should not retry with a bigger budget.

---

## Error Handling Strategy

- **New error cases**: `PlanningFailure` — the planner's expected-failure value, returned via
  `Result<PlanningSuccess, PlanningFailure>`. Never thrown.
- **Error production boundaries**: `PlanningFailure` is created only inside `Planner.Plan`'s
  bound checks and exhaustion exit. Argument-shape violations (null state/goal) throw
  `ArgumentNullException` per `unification-engine`, `fact-store`, and `operator-schemas-and-goals` convention. A host heuristic or cost function that
  throws propagates unwrapped — it is a host bug, and hiding it inside a failure result would
  masquerade a defect as "no plan found" (railway rule: exceptions for bugs, results for expected
  outcomes). A negative computed cost already throws inside the host's own function via the
  `Cost` constructor (`operator-schemas-and-goals`) — the planner performs no cost range checks.
- **User-visible failures**: `PlanningFailureKind` + diagnostics are the whole surface; the
  design commits to hosts being able to distinguish (a) plan found, (b) no plan exists within
  bounds, (c) budget exhausted, (d) call cancelled, and to see how close the search got in
  cases (b)–(d).

---

## Testing Approach

- **Unit tests** (pure layer, no fakes; `TimeProvider` fake for timeout tests):
  - **Worked trace**: the planner design's firewood example verbatim — plan, order, binding
    `?tree ↦ oak3` recorded in the step, cost 7 (extends the existing `FirewoodDomain` fixture).
  - **Soundness**: for every returned plan across the suite, fold `state.Apply(deletes, adds)`
    from `s0` checking each step's preconditions hold before application and the goal holds at
    the end — the epic's "provably reaches" story as an executable assertion helper (`plan-values-and-execution-support`'s
    simulate later replaces the helper's body).
  - **Clobber matrix**: an operator whose delete effect unifies with a protected condition is
    pruned; with an open condition is pruned; the conservative case (delete effect unifiable but
    bindable elsewhere) documented as pruned — pinning conservatism as intended behavior; clobber
    probes do not leak bindings into θ.
  - **Binding choice**: multiple candidate trees → returned plan commits to exactly one; host
    candidate ordering (e.g. prefer `birch7`) changes which one — the `fact-store` ordering seam
    observed end-to-end.
  - **Costs**: cheaper operator preferred between two achieving the same condition; computed cost
    receives θ and `s0`; ground re-evaluation makes `TotalCost` reflect final bindings; default
    cost 1 ⇒ plan cost = plan length.
  - **Heuristic pluggability**: a host heuristic (e.g. constant 0 = Dijkstra) changes expansion
    order but not soundness; default heuristic non-admissibility case documented as a test
    (one operator achieving two conditions still finds a plan).
  - **Bounds**: each bound trips with correct `Kind`; `MaxPlanLength` prunes and flags
    `PlanLengthBoundPruned`; exhaustion on unsolvable goal reports `SearchExhausted`;
    fake-`TimeProvider` timeout requires no real waiting; a pre-cancelled token returns
    `Cancelled` with diagnostics and never throws.
  - **Fast path**: satisfied goal → empty plan, cost 0, zero expansions.
  - **Concurrency**: parallel planning calls over shared `State`/`SchemaSet` values return
    identical, correct plans (mirrors `StateConcurrencyTests`).
  - **Determinism**: repeated identical calls yield structurally equal plans and equal
    `NodesExpanded`.
- **Architecture tests**: layering ruleset extends — `PlanT.Plans` may depend on Terms,
  Unification, States, Operators, Goals; `PlanT.Planning` on all of those plus Plans; nothing
  depends on `PlanT.Planning`.

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **Default bounds**: which default posture when the host passes no options? | Resolved — **`MaxIterations = 20_000` backstop**; `Timeout` and `MaxPlanLength` unbounded by default. Unsolvable/cyclic problems always terminate gracefully; hosts raise or clear the cap deliberately. |
| 2 | **Computed cost under partial bindings** (decision 7): how does `ComputedCost` behave when parameters are unbound at regress time? | Resolved — **two-phase**: evaluate at regress time (partial bindings, host returns lower-bound estimates) for search `g`; re-evaluate fully ground at solution extraction for the reported `PlanStep.Cost`/`TotalCost`. |
| 3 | **Cancellation**: token or timeout-only? | Resolved — **`CancellationToken` accepted and marshaled into the railway**: polled per expansion, exits with `PlanningFailureKind.Cancelled` + diagnostics; never throws `OperationCanceledException` (documented deviation from .NET convention). |
