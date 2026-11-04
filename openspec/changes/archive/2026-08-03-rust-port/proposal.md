# Proposal: Rust Port

> Formerly Epic 11. Archived as Implemented (2026-08-03).
> **Superseded in part by**: `post-port-hardening` (formerly Epic 12) — features Unification Engine, Idiomatic Rust Surface
> **Superseded in part by**: `cross-language-equality-and-rendering-parity` (formerly Epic 13) — features Unification Engine, Operator Schemas and Goals, Plan Values and Execution Support (double and cost rendering)
> **Superseded in part by**: `regression-completeness-step-reuse` (formerly Epic 14) — feature Regressive Planner
> **Superseded in part by**: `complete-clobber-check-disequality-constraints` (formerly Epic 16) — feature Regressive Planner

## Why

`multi-language-repo-layout` bootstrapped an empty-but-buildable Rust workspace whose crate graph mirrors the layering contract, per [ADR-0004](../../../../docs/adr/0004-multi-language-implementations-in-one-repository.md). This change fills it with the library itself, so Rust users get the same planner the .NET implementation provides, answering to the same language-agnostic contract ([ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md), the [planner design](../../../../docs/designs/planner.md)) and the same shared scenario corpus.

Ports the PlanT library to Rust: the unification engine, fact store, operator schemas and goals,
regressive planner, and plan values land in the `rust/` Cargo workspace bootstrapped by `multi-language-repo-layout`,
implementing the same language-agnostic contract (ADR-0001, the planner design) that the .NET
implementation answers to. The port is judged by the shared scenario corpus: the Rust
implementation runs the same corpus files as .NET and must agree with it. Per ADR-0004,
divergence in algorithm or contract requires a new or amended ADR; divergence in language idiom
does not.

## What Changes

### Feature: Unification Engine

The single unification engine over flat terms that serves both fact-store queries and planner
matching, per the design's term model.

- As a developer, I can construct terms (constants, variables, and flat compound facts) as
  immutable values with structural equality, and nested compounds are unrepresentable
- As a developer, I can compute the most general unifier of two terms, receiving either a
  substitution or a definite unification failure as a value
- As a developer, applying a substitution to a term yields the correctly instantiated term,
  and composing substitutions behaves per the design's substitution semantics
- As a developer, I can standardize a clause apart with fresh variables that are guaranteed
  never to collide with variables from any other renaming

### Feature: Fact Store and Immutable State

Prolog-style indexed fact storage over immutable states with structural sharing.

- As a user, I can create a state from a set of ground facts and derive successor states via
  add/delete transitions (`result = (state − deletes) ∪ adds`) without mutating the original
- As a user, I can query a state with a term pattern and receive every matching fact together
  with its binding substitution
- As a developer, states are immutable values with structural equality, and deriving a
  successor state shares structure with its parent rather than copying the full fact set
- As a developer, pattern queries use indexing so that matching does not degrade to a full
  scan of the fact set, and the host can control candidate ordering

### Feature: Operator Schemas and Goals

The STRIPS representation layer: operator schemas with preconditions, effects, and costs, and
goal expressions, validated eagerly at registration.

- As a user, I can define operator schemas with preconditions, add/delete effects, and a
  per-action cost, and group them into a validated schema set
- As a user, invalid schemas (per the design's validation rules) are rejected at
  registration time with a diagnostic identifying the offending schema, not at planning time
- As a user, I can express a goal as a set of positive literals to plan toward
- As a developer, a successfully constructed schema set is guaranteed valid, so the planner
  never re-checks schema invariants

### Feature: Regressive Planner

Lifted backward A* over goal sets, returning sound, near-optimal plans within host-set bounds.

- As a user, I can request a plan from an initial state, a schema set, and a goal, and receive
  either a plan whose actions achieve the goal or a definite failure result
- As a user, plans are sound under interference: the regression's clobber check rejects action
  orderings whose effects would undo previously achieved goals
- As a user, I can bound the search (node expansions, cost limits) and, when a bound trips, I
  receive a failure result carrying diagnostics (e.g. nodes expanded, which bound tripped)
  rather than an exception or a hang
- As a developer, search guidance (heuristic ordering, candidate ordering hooks) matches the
  design's guarantees about plan quality and admissibility
- As a developer, planning is a pure computation over immutable inputs: no IO, no global
  state, and identical inputs yield identical results

### Feature: Plan Values and Execution Support

The plan as an inspectable value, plus the simulate/validate seam for the host's execution loop.

- As a user, a returned plan is a data value I can inspect step by step (actions, bindings,
  costs) without executing anything
- As a user, I can simulate a plan against a state to obtain the sequence of resulting states,
  or a definite report of the first step that fails to apply
- As a user, I can validate a previously obtained plan against a (possibly changed) state and
  learn whether it still achieves the goal, so my execution loop can decide when to replan
- As a developer, simulation and validation never mutate the input state or the plan

### Feature: Scenario Corpus Conformance

The Rust implementation runs the shared scenario corpus and is judged by it.

- As a developer, a Rust corpus runner consumes the corpus JSON files from their shared
  root-level location, without copying or transforming them
- As a developer, every corpus case class (bindings, domains, failures, soundness, validation)
  is executed by the Rust test suite, and a corpus case failure is a failing test naming the
  case
- As a developer, the Rust implementation passes the full corpus, establishing behavioral
  parity with the .NET implementation
- As a developer, corpus cases the runner cannot parse or does not support fail loudly rather
  than being silently skipped

### Feature: Idiomatic Rust Surface

The port speaks Rust, not transliterated C#, while honoring the shared architecture patterns.

- As a user, expected failures (unification failure, planning failure, invalid schemas,
  inapplicable plan steps) are returned as values in Rust's idiomatic error style, and the
  library never panics on any expected failure path
- As a developer, the layering contract is enforced by crate dependencies: the unification
  crate depends on nothing, the fact-store crate only on unification, the planner crate on
  both
- As a developer, the public API is documented and the workspace passes the project's build,
  test, clippy, and formatting gates
- As a developer, any behavioral divergence from the .NET implementation discovered during the
  port is resolved by fixing the deviating side or by a new/amended ADR — never left as silent
  drift

## Capabilities

### New Capabilities

- `rust-implementation`: the Rust implementation of the full PlanT library (unification engine, fact store, operator schemas and goals, regressive planner, plan values), conformant to the shared scenario corpus and idiomatic in its failure and layering surface

### Modified Capabilities

None.

## Impact

The `rust/` Cargo workspace (`plant-unification`, `plant-fact-store`, `plant-planner`), plus the repository docs that described `rust/` as a skeleton. Nothing under `dotnet/` or `typescript/` changes, and no corpus case is added or modified. Covers the scope of `unification-engine` through `scenario-test-corpus`; the TypeScript port follows as `typescript-port`.
