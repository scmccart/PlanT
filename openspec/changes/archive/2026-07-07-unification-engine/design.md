# Design: Unification Engine

> Formerly Epic 01's technical design. Archived as Implemented (2026-07-07). Written 2026-07-04.
> **Superseded in part by**: `cross-language-equality-and-rendering-parity` (formerly Epic 13) — the `Substitution` equality contract

---

## Context

See [proposal.md](proposal.md) for motivation and [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) for the foundation.

## Goals

- A term model (constants, variables, flat facts) as immutable values with structural equality,
  where **nested compound terms are unrepresentable by construction** — the type system enforces
  flatness, exceeding the epic's "rejected at construction" bar.
- Unification that returns the most general unifier or a definite failure — never a partial
  result — and that extends an existing substitution so bindings accumulate across a sequence of
  matches.
- Substitution as an immutable value supporting walk (dereference), apply, and inspection.
- Standardize-apart renaming that produces globally fresh variable names, safe under concurrent
  planning sessions.
- A test per silent-wrong-answer failure mode catalogued in
  [Unification § Practical Considerations](../../../../docs/reference/unification.md#practical-considerations).

## Non-Goals

- The fact store, indexing, or states — Epic 02.
- Operator schemas, goals, validation — Epic 03.
- An **occurs check** — deliberately omitted, and safe to omit: flat facts make the infinite-term
  case unrepresentable (per [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md)
  and the planner design's term model).
- A text syntax / parser for terms (`"mature(?tree)"`): terms are built through the API. A
  language-neutral data format arrives with the scenario corpus (Epic 06).
- Disequality constraints (`?x ≠ oak3`) — deferred by the planner design.

---

## Architecture Overview

This epic bootstraps the .NET codebase: it creates the production project, the test project, and
the solution wiring that CI expects. Per ADR-0001 the unification engine is the bottom layer and
**has no dependencies** — not on other PlanT layers, not on NuGet packages.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `src/PlanT/` — new project, single `PlanT` assembly | `PlanT.Terms` namespace: `Term`, `Constant`, `Variable`, `Fact`, `GroundFact`. `PlanT.Unification` namespace: `Substitution`, `Unifier`, `Renaming`. |
| `tests/PlanT.Tests/` — new project | Unit tests (xUnit v3), including the failure-mode suite. |
| `tests/PlanT.ArchitectureTests/` — new project | ArchUnitNET.xUnit rules enforcing the namespace layering (and future structural conventions), kept separate from behavioral tests. |
| `PlanT.slnx` (repo root) | Solution referencing all three projects. |

Layering is enforced by **namespace convention plus ArchUnitNET rules** in the dedicated
`PlanT.ArchitectureTests` project: code in `PlanT.Terms`/`PlanT.Unification` may not reference
any higher namespace. A single assembly keeps the eventual NuGet package (Epic 07) one package,
while the ArchUnitNET rules give the same guarantee separate projects would.

Cross-cutting: repo-root `Directory.Build.props` already pins C# 14 / .NET 10, warnings-as-errors,
`latest-recommended` analyzers, and artifacts output — the new projects inherit it. No package
references are added to the production assembly (`Directory.Packages.props` gains only the
xUnit v3 packages and ArchUnitNET's xUnit v3 adapter, `TngTech.ArchUnitNET.xUnitV3`, used
exclusively by the test projects). A codebase-wide convention starts here:
**invalid state is unrepresentable** — invariants are pushed to the type shape where possible and
to validated construction otherwise, per the new reference
[Make Illegal States Unrepresentable](../../../../docs/reference/make-illegal-states-unrepresentable.md);
the term model below applies it three times (flatness, groundness, variable provenance). Because the solution lives at the
**repo root** (resolved layout decision — root `PlanT.slnx` with `src/` and `tests/` beside it),
this epic also updates the CI workflows, `.vscode/tasks.json`, and CLAUDE.md, which currently
point at `dotnet/PlanT.slnx`.

---

## Key Types and Interfaces

### New Types

| Type | Kind | Namespace | Purpose |
|------|------|-----------|---------|
| `Term` | abstract record (closed hierarchy) | `PlanT.Terms` | The argument vocabulary: exactly `Constant` or `Variable`. Private-protected constructor so the hierarchy cannot be extended outside the assembly. |
| `Constant` | abstract record (closed hierarchy) | `PlanT.Terms` | A specific object or value (`oak3`, `42`, `4.5`, `true`). A full discriminated union: exactly `StringConstant \| LongConstant \| DoubleConstant \| BoolConstant`. |
| `StringConstant`, `LongConstant`, `DoubleConstant`, `BoolConstant` | sealed records | `PlanT.Terms` | The four constant cases, each with a strongly typed `Value` — no `object` field, no boxing indirection in the model. |
| `Variable` | sealed record | `PlanT.Terms` | A placeholder (`?tree`). Identity is `(Name, Generation)`: hosts can only create generation 0; `Renaming` mints fresh generations — collision between user and generated variables is unrepresentable. |
| `Fact` | class (manual value equality), not a `Term` | `PlanT.Terms` | Functor + `ImmutableArray<Term>` arguments. Because arguments are `Term` and `Fact` is **not** a `Term`, nesting is a compile-time impossibility. |
| `GroundFact` | sealed class (manual value equality), derives from `Fact` | `PlanT.Terms` | A fact whose arguments are `Constant`s only — groundness by construction. The type Epic 02's states admit, so "a pattern in a state" is a compile error. |
| `Substitution` | sealed class, immutable value | `PlanT.Unification` | Bindings `Variable ↦ Term` with walk/apply; structural equality. |
| `Unifier` | static class | `PlanT.Unification` | `Unify` overloads returning `Substitution?` (`null` = definite failure). |
| `Renaming` | sealed class | `PlanT.Unification` | Standardize-apart: consistent fresh renaming across everything applied through one instance. |

### Type sketches

```csharp
public abstract record Term { private protected Term() { } }

public abstract record Constant : Term                // closed DU of the four cases below
{
    private protected Constant() { }

    public static StringConstant Of(string value);    // terse authoring helpers
    public static LongConstant   Of(long value);
    public static DoubleConstant Of(double value);
    public static BoolConstant   Of(bool value);
}

public sealed record StringConstant(string Value) : Constant;  // Value: non-empty
public sealed record LongConstant(long Value)     : Constant;
public sealed record DoubleConstant(double Value) : Constant;  // finite: NaN/±∞ rejected
public sealed record BoolConstant(bool Value)     : Constant;

public sealed record Variable : Term
{
    public string Name { get; }                       // non-empty
    public int Generation { get; }                    // 0 = host-created; internal-only setter path
    public Variable(string name);                     // always generation 0
}

public class Fact : IEquatable<Fact>              // plain class, not a record — see note below
{
    public string Functor { get; }                    // non-empty
    public ImmutableArray<Term> Arguments { get; }    // empty array = propositional fact
    public bool IsGround { get; }                     // computed once at construction

    public Fact(string functor, params Term[] arguments);
    public bool TryGround([NotNullWhen(true)] out GroundFact? ground);  // parse, don't validate
}

public sealed class GroundFact : Fact                 // arguments are Constants — ground by type
{
    public GroundFact(string functor, params Constant[] arguments);
}
```

Implementation note: `ImmutableArray<T>` has reference equality by default, so `Fact` implements
`Equals`/`GetHashCode` over functor + argument sequence explicitly — and **across the hierarchy**:
a ground `Fact` and the equivalent `GroundFact` are equal (functor + arguments decide, not the
runtime type), in both directions. `Fact`/`GroundFact` are plain classes rather than records for
exactly this reason: a record hierarchy's strongly-typed `Equals(Fact?)` overload is synthesized
fresh by the compiler on *every* derived record and cannot be replaced or suppressed by a
user-declared override (confirmed empirically — any attempt fails to compile with CS0111, "already
defines a member," whether or not the base record's own `Equals` is hand-written). That
compiler-generated overload requires its `other` parameter to actually be the derived type before
delegating further, which makes cross-hierarchy equality unavoidably direction-dependent under
records: `fact.Equals(ground)` is true, but `ground.Equals(fact)` is false, even for identical
functor and arguments. Equality must be symmetric here — Task 5's unifier post-condition compares
`θ′.Apply(a)` against `θ′.Apply(b)` where either side may independently be a `GroundFact` or an
equivalent plain, ground `Fact` — so `Fact`/`GroundFact` are plain classes with equality
hand-written once, non-virtually, entirely on `Fact`; `GroundFact` adds no equality members of its
own and inherits Fact's verbatim, which is what keeps every comparison direction consistent. All
term-model types otherwise have value semantics; `ToString` is overridden to the reference notation
(`mature(?tree)`, generation shown as `?tree#17`) for diagnostics and test failure messages.

```csharp
public sealed class Substitution : IEquatable<Substitution>
{
    public static Substitution Empty { get; }

    public Term  Walk(Term term);        // dereference binding chains until constant or unbound var
    public Term  Apply(Term term);       // full replacement
    public Fact  Apply(Fact fact);       // apply to every argument
    public bool  TryGetBinding(Variable variable, out Term term);
    public int   Count { get; }

    internal Substitution Bind(Variable variable, Term term);  // only Unifier extends bindings
}

public static class Unifier
{
    public static Substitution? Unify(Term a, Term b, Substitution substitution);
    public static Substitution? Unify(Fact a, Fact b, Substitution substitution);
}

public sealed class Renaming
{
    public static Renaming CreateFresh();
    public Variable Rename(Variable variable);   // cached: same input ⇒ same fresh variable
    public Term     Apply(Term term);
    public Fact     Apply(Fact fact);
}
```

How bindings are tracked (see also decision 6): `Substitution` wraps an
`ImmutableDictionary<Variable, Term>`; `Renaming` keeps a private per-instance
`Dictionary<Variable, Variable>` cache of original ↦ fresh.

### Design decisions

1. **Invalid state is unrepresentable** (per the
   [reference](../../../../docs/reference/make-illegal-states-unrepresentable.md)) — the term model applies the
   tactic three times:
   - *Flatness by shape*: the epic asks that nested compounds be "rejected at construction with a
     clear error"; making `Fact` a non-`Term` makes the error a compile error instead.
   - *Groundness by type*: `GroundFact` derives from `Fact` but its arguments are `Constant`s
     only, so APIs that require ground facts (Epic 02's states) say so in their signatures.
     `Fact.TryGround` is the parse-don't-validate converter for facts that became ground via
     substitution.
   - *Variable provenance by field*: freshness is a `Generation` component of variable identity
     that only `Renaming` can mint (see decision 5), not a reserved-character naming convention a
     runtime check must police.

   What remains for validated construction is only what shape can't express: empty/whitespace
   functor or name, non-finite `double` payloads → `ArgumentException` at the construction site.

2. **Unification failure is `null`, not an exception.** Per the railway-oriented convention,
   "these two terms don't unify" is an expected, routine outcome — it is the planner's inner-loop
   "try the next candidate" signal and must be allocation-free. A nullable return is the
   lightest-weight failure-as-value encoding; there is nothing to diagnose about a failure, so no
   error payload is needed.

3. **The algorithm is Robinson's, minus the occurs check**, exactly as pseudocoded in the
   unification reference: walk both sides, bind variables (walk-before-bind prevents binding
   cycles like `{?x↦?y, ?y↦?x}`), compare constants, and for fact-vs-fact require same
   functor/arity then thread the substitution left-to-right through argument pairs.

4. **Constants are a full discriminated union** — `StringConstant | LongConstant |
   DoubleConstant | BoolConstant`, the repo's derived-record DU idiom, with no `object`-typed
   field anywhere in the model. Each case exposes a strongly typed `Value`, pattern-matches
   exhaustively (`Constant` is closed via a private-protected constructor), and cross-type
   inequality is not a rule anyone wrote but a consequence of record equality: two different
   derived types are never equal, so `LongConstant(1) ≠ DoubleConstant(1.0) ≠
   StringConstant("1")` and unifying them fails. No implicit numeric coercion exists anywhere in
   the engine — unification stays purely syntactic. The closed set keeps equality/hashing well
   defined and maps directly onto a TypeScript tagged union and a Rust enum; doubles must be
   finite (NaN would break reflexive equality; rejected at construction). `Constant.Of(...)`
   overloads exist purely as terse authoring sugar over the case constructors.

5. **Freshness is typed identity, not naming convention.** A variable's identity is
   `(Name, Generation)`. The public `Variable` constructor always produces generation 0, and only
   `Renaming` can create higher generations, drawing from a single process-wide `static long`
   counter via `Interlocked.Increment`. A fresh copy of `?tree` keeps its readable name and gets
   generation *n* (displayed `?tree#17`; re-renaming replaces the generation, so display stays
   readable). Collisions are unrepresentable rather than avoided: a generated variable cannot
   equal any user variable (generation 0 is unreachable from `Renaming`) or any other renamed
   copy (the counter never repeats) — including across threads and concurrent planning sessions.
   Renaming is *consistent per `Renaming` instance*: every occurrence of `?tree` across all facts
   applied through one instance maps to the same fresh variable, which is what lets a whole
   schema (preconditions + effects) be renamed coherently in Epic 03.

6. **Bindings are a persistent map, extended only by the unifier.** A `Substitution` wraps an
   `ImmutableDictionary<Variable, Term>` — the immutable-map option from the unification
   reference's binding-representation guidance, chosen over Prolog's mutate-and-trail because it
   makes backtracking and thread safety free: extending a substitution returns a **new** value
   sharing structure with its parent, so a choice point is simply "keep the old reference".
   The mechanics:
   - **Writing**: `Bind` is `internal` — only `Unifier` can add entries, and it binds only
     *walked* (unbound) variables, which is what makes `{?x↦?y, ?y↦?x}` cycles impossible and
     keeps every stored chain finite.
   - **Reading**: bindings may chain (`?log ↦ ?tree ↦ oak3` arises when goal variables unify
     with schema variables that later resolve against facts). `Walk` dereferences one term
     through the chain to its end (a constant or an unbound variable); `Apply` walks every
     variable position in a term or fact. Chains are walked lazily at read time, not compressed
     at write time — v1 does no path compression or union-find style optimization (an Epic 09
     benchmarking question, not a correctness one).
   - `Renaming` tracks its original ↦ fresh mapping in a private per-instance mutable
     `Dictionary<Variable, Variable>` — invisible in the API, safe because instances are
     created per use and never shared (only the generation *counter* is global and atomic);
     it is a rename cache, not a substitution, and never interacts with `Substitution` state.

---

## Data Flow / Sequence

### Use Case: Match a precondition against a fact

1. Caller holds pattern `mature(?tree)`, fact `mature(oak3)`, and the accumulated `θ`.
2. `Unifier.Unify(pattern, fact, θ)` — functor/arity match, then argument-wise unification.
3. Result `θ′ = θ ∪ {?tree ↦ oak3}` (a new value; `θ` is untouched and remains valid as the
   backtracking point), or `null` if any pair fails.

### Use Case: Accumulate bindings across a conjunction

1. Conditions `mature(?tree)`, `near(agent, ?tree)` are matched in sequence.
2. The `θ′` from the first match is passed as the input substitution to the second, so the second
   match sees `?tree` already bound and can only succeed on the *same* tree.
3. Any failure returns `null`; the caller resumes from the previous substitution value.

### Use Case: Standardize a term set apart

1. Caller creates `Renaming.CreateFresh()` per use (per schema instantiation, per session — every
   independent use gets its own instance).
2. Applies it to each fact in the set; shared variables stay shared *within* the set, and no
   variable is shared with any other copy ever made.

---

## Error Handling Strategy

- **New error cases**: none as values. Unification failure is `null` (an expected result, not an
  error). Construction contract violations — empty functor/string-constant/variable name, a non-finite
  `double` payload — throw `ArgumentException` eagerly at construction, consistent with the repo's
  "validate eagerly, fail loudly at definition time" stance (cf. Epic 03 registration).
- **Error production boundaries**: only constructors throw. `Unify`, `Walk`, `Apply`, and
  `Rename` never throw for any values that were successfully constructed.
- **User-visible failures**: `ArgumentException` messages name the offending value and the rule
  it broke (e.g. `"Constant payload must be finite; got double 'NaN'"`). Everything else the epic
  might have policed at runtime — nesting, groundness, fresh-name collisions — is unrepresentable
  and produces compile errors instead.

---

## Testing Approach

- **Unit tests** (`PlanT.Tests` on xUnit v3, no fakes needed — the layer is pure):
  - **Worked-examples table**: a data-driven test mirroring the examples table in the unification
    reference (constant/constant, variable binding, functor mismatch, arity mismatch, `at(?x,?x)`
    vs `at(axe1, shed)`, multi-argument success), asserting both outcome and exact bindings.
  - **Silent-wrong-answer suite** — one named test per failure mode from the reference's
    Practical Considerations, the epic's explicit acceptance criterion:

    | Failure mode | Test |
    |---|---|
    | Substitution not threaded across arguments | `at(?x, ?x)` vs `at(axe1, shed)` must fail |
    | Over-commitment (not most general) | `p(?x, ?y)` vs `p(?y, ?z)` binds var↦var only; a further substitution can still reach any unifier |
    | Binding chains not walked | `Apply` under `{?x↦?y, ?y↦oak3}` yields `oak3`; unify against a *bound-through-chain* variable respects the chain's end |
    | Extension ignored | unifying `mature(?tree)` with `mature(birch7)` under `{?tree↦oak3}` must fail |
    | Standardize-apart skipped | two renamed copies of the same fact set share no variables; unifying copy A's `?tree#i` binds nothing in copy B |
    | Variable-variable cycle | `unify(?x, ?y)` then `unify(?y, ?x)` terminates with a walkable substitution |
  - **Groundness**: `IsGround` across propositional, ground multi-arg, and pattern facts;
    `TryGround` succeeds exactly when `IsGround`, and a ground `Fact` equals its `GroundFact`
    counterpart (cross-hierarchy equality, same hash).
  - **Value semantics**: structural equality and hash agreement for `Term`s, `Fact`s (including
    the `ImmutableArray` pitfall), and `Substitution`s; cross-case constant inequality
    (`LongConstant(1)` vs `DoubleConstant(1.0)` vs `StringConstant("1")` — pairwise unequal and
    non-unifying).
  - **Post-condition property**: for every successful case in the tables,
    `θ′.Apply(a) == θ′.Apply(b)` — the definitional check on unification, run as an extra assert
    over the same data rather than a property-testing dependency.
  - **Concurrency**: N threads × M renamings of the same fact set produce N·M·(vars) pairwise
    distinct fresh variables (distinct generations).
- **Architecture/convention tests** (`PlanT.ArchitectureTests`, ArchUnitNET.xUnit): rules
  asserting `PlanT.Terms` and `PlanT.Unification` types depend on no higher PlanT namespaces
  (the "no dependencies" layering rule, machine-checked from this epic onward). Later epics add
  their layers to the same ruleset.

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **Solution location**: `dotnet/` subtree vs. repo root? | Resolved — **root layout**: `PlanT.slnx` at the repo root with `src/` and `tests/` beside it. CI workflows, `.vscode/tasks.json`, and CLAUDE.md are updated from `dotnet/**` paths as part of this epic. |
| 2 | **One assembly vs. project-per-layer**? | Resolved — **single `PlanT` assembly** with layered namespaces; layering enforced by an architecture test. |
| 3 | **Constant representation**: string symbols only vs. typed payloads? | Resolved — **typed payloads as a full discriminated union**: `StringConstant \| LongConstant \| DoubleConstant \| BoolConstant`, each a sealed record with a strongly typed `Value` (no `object` backing field); cross-case never equal, no coercion. |
| 4 | **Test framework**? | Resolved — **xUnit v3**; its packages are the first entries in `Directory.Packages.props`. |
