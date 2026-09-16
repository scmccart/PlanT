# Epic 01 — Unification Engine: Implementation Plan

> **Epic**: [`docs/epics/01-unification-engine.md`](../epics/01-unification-engine.md)
> **Design**: [`docs/designs/01-unification-engine-design.md`](../designs/01-unification-engine-design.md)
> **Status**: Implemented
> **Superseded in part by**: [Epic 13 — Cross-Language Equality and Rendering Parity](13-cross-language-equality-and-rendering-parity-plan.md) — the `Substitution` equality contract

---

## Overview

This epic bootstraps the entire .NET codebase, so the first task is repository plumbing: the
three projects, the root-layout solution (per the design's resolved layout decision), and the
CI/tasks/CLAUDE.md repointing away from `dotnet/**` paths — everything after it is pure library
code landing in an already-green pipeline. The library tasks then follow the type dependency
order from the design: leaf term types (constants, variables) → facts built from them →
substitutions over them → the unifier that ties terms and substitutions together → renaming,
which needs everything before it for meaningful tests. The final task consolidates the epic's
explicit acceptance criterion — one named test per silent-wrong-answer failure mode — and the
ArchUnitNET layering rules, closing the epic with the machine-checked guarantees in place.

Every task leaves `dotnet build`, `dotnet test`, and `dotnet format --verify-no-changes` passing
against `PlanT.slnx`.

---

## Task List

- [x] **Task 1: Solution bootstrap and CI repoint**
  Create `src/PlanT/` (net10.0 class library, no package references), `tests/PlanT.Tests/`
  (xUnit v3), and `tests/PlanT.ArchitectureTests/` (ArchUnitNET xUnit v3 adapter), wire all
  three into the root `PlanT.slnx`, and add the test packages to `Directory.Packages.props`
  (version-less `PackageReference` in the csproj files). Update the CI workflows,
  `.vscode/tasks.json`, and CLAUDE.md from `dotnet/PlanT.slnx` paths to the root solution,
  including the workflows' stale `DOTNET_VERSION: 9.0.x`. Done: one placeholder test per test
  project passes; build, test, and format-verify succeed locally and in CI on a PR.

- [x] **Task 2: Term model — constants and variables**
  Implement the closed `Term` hierarchy: abstract `Term` and `Constant` (private-protected
  constructors), the four-case constant union `StringConstant | LongConstant | DoubleConstant |
  BoolConstant` with `Constant.Of(...)` helpers, and `Variable` with `(Name, Generation)`
  identity where the public constructor always produces generation 0. Construction validation:
  non-empty names/strings, finite doubles. Done: value-semantics tests pass (structural equality
  and hash agreement, cross-case constant inequality, generation-0 invariant), construction
  violations throw `ArgumentException` naming the value and rule, and `ToString` renders the
  reference notation (`oak3`, `?tree`).
  Depends on: Task 1

- [x] **Task 3: Facts — flat compounds and GroundFact**
  Implement `Fact` (functor + `ImmutableArray<Term>` arguments, `IsGround` computed at
  construction) and `GroundFact : Fact` (constant-only arguments), with explicit
  `Equals`/`GetHashCode` over functor + argument sequence that works **across the hierarchy**
  (a ground `Fact` equals its `GroundFact` counterpart; the `ImmutableArray` reference-equality
  pitfall is handled), plus `Fact.TryGround` as the parse-don't-validate converter. Done:
  groundness tests pass (`IsGround` across propositional/ground/pattern facts, `TryGround`
  succeeds exactly when `IsGround`), cross-hierarchy equality and hash agreement hold, and
  `ToString` renders `mature(?tree)` notation.
  Depends on: Task 2

- [x] **Task 4: Substitution — persistent bindings with walk and apply**
  Implement `Substitution` backed by `ImmutableDictionary<Variable, Term>`: `Empty`, `Walk`
  (dereference binding chains to a constant or unbound variable), `Apply` over `Term` and
  `Fact`, `TryGetBinding`, `Count`, structural equality, and the `internal Bind` that only the
  unifier may call. Done: chain-walking tests pass (`{?x↦?y, ?y↦oak3}` applies to `oak3`),
  extension returns a new value leaving the parent untouched, and substitution value semantics
  hold.
  Depends on: Task 3

- [x] **Task 5: Unifier — MGU or definite failure**
  Implement `Unifier.Unify(Term, Term, Substitution)` and `Unify(Fact, Fact, Substitution)`
  per the design's Robinson-minus-occurs-check algorithm: walk both sides before binding,
  bind only walked variables, compare constants by case-and-value, and thread the substitution
  left-to-right through same-functor/arity argument pairs, returning `Substitution?` with
  `null` as definite failure. Done: the data-driven worked-examples suite (mirroring the
  unification reference's table) passes with exact-binding assertions, and the definitional
  post-condition `θ′.Apply(a) == θ′.Apply(b)` holds as an extra assert over every successful
  case.
  Depends on: Task 4

- [x] **Task 6: Renaming — standardize-apart with typed freshness**
  Implement `Renaming`: `CreateFresh`, cached `Rename` (per-instance
  `Dictionary<Variable, Variable>`), `Apply` over `Term` and `Fact`, drawing generations from
  the process-wide `Interlocked` counter; re-renaming replaces the generation rather than
  stacking, and generated variables display as `?tree#17`. Done: within-instance consistency
  holds (every occurrence of a variable across applied facts maps to the same fresh variable),
  two copies share no variables, and the concurrency test (N threads × M renamings yield
  pairwise-distinct fresh variables) passes.
  Depends on: Task 5

- [x] **Task 7: Silent-wrong-answer suite and architecture rules**
  Consolidate the epic's acceptance criterion: one **named** test per failure mode from the
  unification reference's Practical Considerations (substitution threading, over-commitment/MGU,
  unwalked chains, ignored extension, skipped standardize-apart, variable-variable cycles),
  cross-referencing the design's failure-mode table — adding any not already covered by Tasks
  4–6 and naming the ones that are. Add the ArchUnitNET rules to `PlanT.ArchitectureTests`:
  `PlanT.Terms` and `PlanT.Unification` depend on no higher PlanT namespaces. Done: the full
  suite is green and the layering rule fails if a forward dependency is introduced.
  Depends on: Task 5, Task 6

---

## Notes

- **Task 1 is the only task that touches repository infrastructure**; if CI cannot be exercised
  immediately (no PR open), local build/test/format-verify plus a workflow-syntax check is the
  fallback, and the first PR of the epic validates it for real.
- The `#` character needs **no reservation** in variable names — freshness is the `Generation`
  field, not a naming convention (design decision 5); `#` appears only in display output.
- `Substitution.Bind` being `internal` means the unifier and substitution land in the same
  namespace boundary deliberately; tests exercise binding exclusively through `Unify`, keeping
  the walk-before-bind invariant (design decision 6) out of reach of misuse.
- Epic 02 consumes `GroundFact` and `Fact.TryGround` directly; nothing in this plan may be
  descoped without revisiting the Epic 02 design's groundness-by-type decision.
