# Design: Operator Schemas and Goals

> Formerly `operator-schemas-and-goals`'s technical design. Archived as Implemented (2026-07-07). Written 2026-07-04.
> **Superseded in part by**: `post-port-hardening` (formerly Epic 12) — registration-time validation rules

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation.

## Goals

- Lifted STRIPS operator schemas — name, parameters, preconditions, add list, delete list — with
  variables shared freely between preconditions and effects.
- Eager registration-time validation producing **all** errors at once, each naming the offending
  schema, the offending term or variable, and the likely fix; a collection that passes is safe to
  instantiate during search with no further definition checks.
- Action costs: static numbers, or host cost functions over `(bindings, current state)`;
  non-negative enforced; documented default for schemas that specify nothing.
- Goals as existential conjunctions of facts, with satisfaction checking against a `State` that
  yields the satisfying bindings.
- Standardize-apart at the schema level: a coherent fresh-variable copy of a whole schema, the
  operation `regressive-planner`'s regress move performs at every schema use.
- The repo's first railway-oriented result type, `Result<TValue, TError>`, introduced where the
  first expected-failure-as-value API lands (schema registration) and reused by later epics.

## Non-Goals

- The planner itself — regression, clobber check, heuristics, A\* are `regressive-planner`. This epic delivers
  what `regressive-planner` consumes.
- Operator *instances* / plan steps as output values — `plan-values-and-execution-support` (plan values).
- Goal **selection** or utility/arbitration — the host decides *which* goal, per the GOAP
  layering; explicitly out of scope in the epic.
- STRIPS extensions (conditional effects, negative preconditions, numeric fluents) — deferred by
  ADR-0001; each needs a new ADR.
- Disjunctive or negated goals — a goal is a conjunction of positive facts, matching the planner
  design.

---

## Architecture Overview

Third layer: depends on the unification engine (`unification-engine`) and the fact store (`fact-store`) — the store
because cost functions and goal satisfaction take a `State`. Consumed by the planner (`regressive-planner`).

| Project / Module | Role in this epic |
|------------------|-------------------|
| `src/PlanT/` — `PlanT.Operators` namespace (new) | `OperatorSchema`, `Cost`, `ActionCost` hierarchy, `SchemaSet`, validation error types. |
| `src/PlanT/` — `PlanT.Goals` namespace (new) | `Goal` and satisfaction checking. |
| `src/PlanT/` — `PlanT` root namespace | `Result<TValue, TError>` (shared railway primitive; first consumer is `SchemaSet.Create`). |
| `tests/PlanT.Tests/` | Validation matrix, cost tests, goal-satisfaction tests. |
| `tests/PlanT.ArchitectureTests/` | The ArchUnitNET layering ruleset extends to `PlanT.Operators`/`PlanT.Goals`. |

Cross-cutting: still zero package dependencies. Note the layering refinement to the planner
design's architecture diagram: the Operators layer references the store's `State` type (in cost
function and goal signatures), so the dependency order is Unification ← States ← Operators/Goals
← Planner.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Namespace | Purpose |
|------|------|-----------|---------|
| `OperatorSchema` | sealed record | `PlanT.Operators` | One lifted action definition; construction validates *shape*, `SchemaSet` validates *semantics*. |
| `Cost` | readonly record struct | `PlanT.Operators` | A validated cost amount: finite and non-negative **by construction** — an invalid cost value cannot exist. |
| `ActionCost` | abstract record (closed) | `PlanT.Operators` | Cost specification as a value: `StaticCost` or `ComputedCost`. |
| `StaticCost` | sealed record | `PlanT.Operators` | A fixed `Cost`. |
| `ComputedCost` | sealed record | `PlanT.Operators` | Host function `(Substitution, State) → Cost`, evaluated at instantiation time. |
| `SchemaSet` | sealed class | `PlanT.Operators` | Validated, immutable schema collection — the register-once-reuse-everywhere value. |
| `SchemaValidationError` | sealed record | `PlanT.Operators` | One finding: schema name, error kind, offending symbol, message with suggested fix. |
| `SchemaValidationErrors` | sealed class (`IReadOnlyList<SchemaValidationError>`) | `PlanT.Operators` | All findings from one `Create` call. |
| `Goal` | sealed record | `PlanT.Goals` | Existential conjunction of facts with satisfaction checking. |
| `Result<TValue, TError>` | readonly struct | `PlanT` | Minimal railway result: success with value or failure with error. |

### Type sketches

```csharp
public sealed record OperatorSchema
{
    public string Name { get; }
    public ImmutableArray<Variable> Parameters { get; }
    public ImmutableArray<Fact> Preconditions { get; }
    public ImmutableArray<Fact> AddList { get; }
    public ImmutableArray<Fact> DeleteList { get; }
    public ActionCost Cost { get; }                    // defaults to StaticCost(1)

    public OperatorSchema StandardizeApart();          // fresh-variable coherent copy
}

public readonly record struct Cost
{
    public double Value { get; }
    public Cost(double value);                         // throws unless finite and ≥ 0
    public static implicit operator Cost(double value); // same validation — `cost: 4` just works
}

public abstract record ActionCost
{
    public Cost Evaluate(Substitution bindings, State state);
}
public sealed record StaticCost(Cost Value) : ActionCost;
public sealed record ComputedCost(Func<Substitution, State, Cost> Compute) : ActionCost;

public sealed class SchemaSet
{
    public static Result<SchemaSet, SchemaValidationErrors> Create(
        IEnumerable<OperatorSchema> schemas);

    public IReadOnlyList<OperatorSchema> Schemas { get; }
    public OperatorSchema this[string name, int arity] { get; }   // arity = parameter count
}

public sealed record Goal
{
    public ImmutableArray<Fact> Conditions { get; }
    public static Goal Of(params Fact[] conditions);

    public IEnumerable<Substitution> Satisfy(State state);            // all solutions, lazy
    public bool IsSatisfiedBy(State state,
        [NotNullWhen(true)] out Substitution? bindings);              // first solution
}

public readonly struct Result<TValue, TError>
{
    public bool IsSuccess { get; }
    public TValue Value { get; }        // throws InvalidOperationException if !IsSuccess
    public TError Error { get; }        // throws InvalidOperationException if IsSuccess
    public TResult Match<TResult>(Func<TValue, TResult> onSuccess,
                                  Func<TError, TResult> onFailure);
}
```

### Design decisions

1. **Two-phase validation, matching the epic's split.** `OperatorSchema`'s constructor enforces
   only local shape contracts (non-empty name, no null lists) with `ArgumentException`, like every
   other value type in the codebase. *Semantic* validation — the checks whose failure the host
   should collect and report as modeling feedback — lives in `SchemaSet.Create`, which walks every
   schema, gathers **every** finding, and returns
   `Result<SchemaSet, SchemaValidationErrors>`. This is the repo's first
   railway-oriented boundary, and it is also the **proof-carrying-wrapper** rung of
   [Make Illegal States Unrepresentable](../../../../docs/reference/make-illegal-states-unrepresentable.md):
   the cross-schema invariants (bindable effect variables, signature uniqueness) cannot be
   expressed in any single schema's shape, so the *aggregate* type carries the proof —
   `SchemaSet.Create` is the only way to obtain a `SchemaSet`, so possessing one certifies
   validity, and plan-time instantiation performs no further definition checks. A bare
   `OperatorSchema` is unvalidated authoring data; the planner's signature (`regressive-planner`) accepts
   only `SchemaSet`.

2. **Validation rules** (each `SchemaValidationError` carries `SchemaName`, a `Kind` enum,
   the offending symbol, and a message ending in a concrete suggestion):

   | Kind | Rule | Suggested fix in message |
   |---|---|---|
   | `UnboundEffectVariable` | A variable in `AddList`/`DeleteList` appears in no parameter and no precondition | "add `?x` to the parameters or constrain it in a precondition" |
   | `DuplicateSchemaSignature` | Two schemas share `Name` **and** arity (parameter count) — same-name schemas with different arities are legal, Prolog-style | "plan steps are identified by name/arity; rename one or change its parameters" |
   | `UnusedParameter` | A parameter appears in no precondition and no effect | "remove the parameter or use it — it can only ever reach a plan step unbound" |

   Two of the epic's registration criteria are satisfied **at compile time** rather than by
   runtime rules, recorded here so the acceptance criteria stay traceable: nested (non-flat)
   terms are unrepresentable (`unification-engine`'s term model), and a negative static cost is
   unrepresentable (the `Cost` struct below).

3. **Cost validity is carried by the `Cost` value type, not checked by consumers** — the
   validated-construction rung of
   [Make Illegal States Unrepresentable](../../../../docs/reference/make-illegal-states-unrepresentable.md).
   `Cost` is a readonly record struct whose constructor (and validating implicit conversion from
   `double`) rejects negative, NaN, and infinite values with `ArgumentOutOfRangeException` — an
   invalid cost **cannot exist as a value**. The consequences fall out for free: a bad static cost fails
   at schema definition; a host cost function that computes a negative amount throws *inside the
   host's own function* at the moment it constructs its return value, with the host's stack in
   view — the earliest detectable point for a bug that would otherwise silently corrupt A\*'s
   optimality. The planner and `Evaluate` perform no range checks at all. `ActionCost` itself
   stays a closed two-case hierarchy (`StaticCost` / `ComputedCost`), the derived-record
   discriminated-union idiom. The default cost is **`StaticCost(1)`** — every unpriced action
   costs the same, making plan cost default to plan length, the documented, least-surprising
   baseline.

4. **`StandardizeApart` lives on the schema.** It creates one `Renaming` (`unification-engine`) and applies it
   across parameters, preconditions, and both effect lists, so sharing *within* the schema is
   preserved while nothing is shared with any other copy. `regressive-planner` calls this per regress move;
   putting it here keeps the renaming-coherence rule in the layer that owns the schema's shape.
   `Cost` transfers untouched — a `ComputedCost` receives the accumulated substitution at
   evaluation time, which by then binds the renamed variables.

5. **Goal satisfaction is a backtracking fold over `fact-store`'s `Match`.** Conditions are matched
   left to right in the order the host gave them; each match's extended substitution feeds the
   next condition, and the enumeration backtracks through remaining candidates on failure —
   exactly the conjunctive-query pattern `fact-store` was shaped for. Variables are existential and
   shared across conditions: `log(?x) ∧ felled(?x)` requires one object satisfying both. All
   solutions are enumerated lazily; `IsSatisfiedBy` takes the first. An empty goal is trivially
   satisfied with empty bindings. (Smarter condition ordering — fewest-candidates-first — is the
   planner's concern in `regressive-planner`, not baked in here.)

6. **`Result<TValue, TError>` stays minimal** — success/failure, value/error accessors that throw
   on wrong-side access, and `Match`. No monadic combinator suite until a second consumer proves
   the need; the planner's failure result (`regressive-planner`/05) is expected to be a domain-specific type
   that may or may not reuse this struct.

---

## Data Flow / Sequence

### Use Case: Define and register a schema collection

1. Host builds schemas with the record constructor/builder syntax:
   `new OperatorSchema("ChopLog", [tree], pre: [mature(tree), hasAxe], add: [log(tree), felled(tree)], del: [mature(tree)], cost: new StaticCost(4))`.
2. `SchemaSet.Create(schemas)` walks all schemas, collecting every violation.
3. Failure: `Result` carries `SchemaValidationErrors`; the host reports all findings at once
   (e.g. at game-content load time). Success: the `SchemaSet` value is reused across every
   subsequent planning call — registration happens once.

### Use Case: Check whether a goal already holds

1. `Goal.Of(log(?any), at(agent, camp)).IsSatisfiedBy(state, out var bindings)`.
2. `log(?any)` matches via the `log/1` index bucket, binding `?any`; `at(agent, camp)` is ground
   and collapses to a membership check.
3. True with `bindings = {?any ↦ oak3}` — the host learns *which* log satisfies the goal — or
   false after candidates are exhausted. (`regressive-planner` uses the same call as its "goal already
   satisfied, empty plan" fast path.)

### Use Case: Cost evaluation during search (`regressive-planner`'s view)

1. Planner regresses through a standardized-apart copy: `var o = schema.StandardizeApart()`.
2. On instantiation with accumulated bindings θ: `var c = o.Cost.Evaluate(θ, s0)`.
3. `ComputedCost` computes e.g. distance from the agent to θ's binding of `?tree#17` and returns
   it as a `Cost` — validated at construction, inside the host function. The planner adds the
   value to `g` with no further checks.

---

## Error Handling Strategy

- **New error cases**: `SchemaValidationErrors` (the first expected-failure value in the repo),
  returned — never thrown — from `SchemaSet.Create` via `Result`.
- **Error production boundaries**: semantic errors are *created* only in `SchemaSet.Create`.
  Shape contracts throw `ArgumentException` at construction (consistent with `unification-engine` and `fact-store`);
  `Cost` construction throws `ArgumentOutOfRangeException` for negative/NaN/infinite values —
  which means a buggy host cost function fails inside its own body, at the earliest detectable
  moment, and `Evaluate` itself never throws. `Goal.Satisfy` yielding nothing is the expected
  "not satisfied" outcome, not an error.
- **User-visible failures**: every `SchemaValidationError` message follows
  *"Schema '{name}': {what is wrong}; {how to fix it}"* — e.g.
  `"Schema 'ChopLog': effect variable '?where' appears in no parameter or precondition; add it to the parameters or constrain it in a precondition."`

---

## Testing Approach

- **Unit tests** (pure layer; states built via `fact-store`, no fakes):
  - **Validation matrix**: for each rule — a passing schema, a failing schema, and assertions on
    the error's kind, schema name, offending symbol, and fix suggestion; a multi-error collection
    returns *all* findings in one result (e.g. two bad schemas + one duplicate signature ⇒ 3
    errors); same name at different arities registers cleanly and both resolve through the
    name/arity indexer; a valid set round-trips to an indexable `SchemaSet`.
  - **Costs**: default is `StaticCost(1)`; `Cost` construction (and the implicit `double`
    conversion) rejects negative, NaN, and infinite values; computed cost receives the exact
    bindings and state passed in; a host function constructing a negative `Cost` throws from
    within the function; zero cost is legal in both forms.
  - **Standardize-apart**: within-copy sharing preserved (`?tree` in precondition and add list
    rename to the *same* fresh variable); two copies share nothing; original schema unchanged;
    double standardization keeps names readable (`unification-engine`'s suffix-stripping).
  - **Goal satisfaction**: ground goal = membership; existential binding returned; shared
    variable across conditions forces one consistent object (`log(?x) ∧ felled(?x)` with
    `log(oak3), felled(birch7)` present must *fail*); multiple solutions enumerated exactly and
    lazily; empty goal trivially satisfied; unsatisfied goal yields empty enumeration.
  - **Result type**: wrong-side access throws; `Match` dispatches correctly.
  - **Worked-example integration**: the planner design's firewood domain (GetAxe / ChopLog /
    MakeFirewood) registered as a `SchemaSet` and goal-checked against its fact set — the shared
    fixture `regressive-planner`'s tests will grow from.
- **Architecture/convention tests** (`PlanT.ArchitectureTests`, ArchUnitNET.xUnit): layering
  ruleset extended — `PlanT.Operators`/`PlanT.Goals` may depend on `PlanT.Terms`,
  `PlanT.Unification`, `PlanT.States`, and the root `PlanT` namespace only.

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **Unused parameters**: registration error or tolerated? | Resolved — **registration error** (`UnusedParameter`); it can only ever reach a plan step unbound. |
| 2 | **Negative computed cost at plan time**: how is it surfaced? | Resolved — **validated `Cost` struct**: cost functions return `Cost`, whose construction rejects negative/NaN/infinite values, so a buggy host function throws inside its own body. No consumer-side checks, no planner involvement. |
| 3 | **Duplicate schema names**: hard error or arity overloads? | Resolved — **arity overloads allowed**, Prolog-style: uniqueness key is `(Name, arity)`; diagnostics and the `SchemaSet` indexer reference name/arity pairs. |
