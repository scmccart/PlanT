# Proposal: TypeScript Port

> Formerly Epic 17. Archived as Implemented (2026-10-24).
> **Superseded in part by**: `node-toolchain-migration` (formerly Epic 18) — feature Published Package Carries the Port

## Why

Ports the PlanT library to TypeScript: the unification engine, fact store, operator schemas and
goals, regressive planner, and plan values land in the `typescript/` Deno project bootstrapped by
`multi-language-repo-layout`, implementing the same language-agnostic contract (ADR-0001, the planner design) that the
.NET and Rust implementations answer to. The port targets the contract **as it stands today**:
the design as amended by ADR-0005 (bindable parameters), ADR-0006 (substitution equality by
walked resolution), ADR-0008 (step reuse in regression), and ADR-0009 (the complete clobber
check through nogoods), not the narrower contract the Rust port originally landed against. The
port is judged by the shared scenario corpus: the TypeScript implementation runs the same corpus
files as .NET and Rust and must agree with them. Per ADR-0004, divergence in algorithm or
contract requires a new or amended ADR; divergence in language idiom does not. Depends on
`unification-engine` through `scenario-test-corpus`, `multi-language-repo-layout`, and `rust-port`
through `complete-clobber-check-disequality-constraints` (the current state of the shared design
and corpus), and on `automated-releases` (the TypeScript package publishing path the port ships
through).

## What Changes

### Feature: Unification Engine

The single unification engine over flat terms that serves both fact-store queries and planner
matching, per the design's term model.

- As a developer, I can construct terms (constants, variables, and flat compound facts) as
  immutable values with structural equality, and nested compounds are unrepresentable
- As a developer, numeric constants honor the design's invariants (no NaN, no infinities) and
  cannot be constructed in a way that bypasses them
- As a developer, I can compute the most general unifier of two terms, receiving either a
  substitution or a definite unification failure as a value
- As a developer, applying a substitution to a term yields the correctly instantiated term,
  composing substitutions behaves per the design's substitution semantics, and two
  substitutions are equal exactly when they resolve every variable to the same walked result
- As a developer, I can standardize a clause apart with fresh variables that are guaranteed
  never to collide with variables from any other renaming
- As a developer, terms, constants, and costs render to text exactly as the .NET and Rust
  implementations render them, including the scientific-notation form for very large and very
  small doubles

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
- As a user, invalid schemas (per the design's validation rules, including the
  bindable-parameter rule) are rejected at registration time with a diagnostic identifying the
  offending schema, not at planning time
- As a user, I can express a goal as a set of positive literals to plan toward
- As a developer, a successfully constructed schema set is guaranteed valid, so the planner
  never re-checks schema invariants

### Feature: Regressive Planner

Lifted backward A* over goal sets, returning sound, near-optimal plans within host-set bounds.

- As a user, I can request a plan from an initial state, a schema set, and a goal, and receive
  either a plan whose actions achieve the goal or a definite failure result
- As a user, one operator instance discharges every open condition it achieves, so plans the
  design recovers through step reuse are found
- As a user, plans are sound under interference: the clobber check rejects an action ordering
  only when a delete effect must denote a protected or open condition, carrying the design's
  nogood constraints on the branch so that orderings conservatism would have pruned are kept
- As a user, I can bound the search (node expansions, cost limits) and, when a bound trips, I
  receive a failure result carrying diagnostics (e.g. nodes expanded, which bound tripped)
  rather than an exception or a hang
- As a developer, search guidance (heuristic ordering, condition selection, candidate ordering
  hooks) matches the design's guarantees about plan quality and admissibility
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

The TypeScript implementation runs the shared scenario corpus and is judged by it.

- As a developer, a TypeScript corpus runner consumes the corpus JSON files from their shared
  root-level location, without copying or transforming them
- As a developer, every corpus case class is executed by the TypeScript test suite, and a
  corpus case failure is a failing test naming the case
- As a developer, the TypeScript implementation passes the full corpus, including the cases
  `post-port-hardening`, `regression-completeness-step-reuse`, and `complete-clobber-check-disequality-constraints` added, establishing behavioral parity with the .NET and Rust
  implementations
- As a developer, corpus cases the runner cannot parse or does not support fail loudly rather
  than being silently skipped

### Feature: Idiomatic TypeScript Surface

The port speaks TypeScript, not transliterated C# or Rust, while honoring the shared
architecture patterns.

- As a user, expected failures (unification failure, planning failure, invalid schemas,
  inapplicable plan steps) are returned as values in a discriminated-union result style, and
  the library never throws on any expected failure path
- As a user, terms, states, plans, and results are immutable values that TypeScript's type
  system reports as read-only, and illegal shapes (nested compounds, non-ground states) are
  unrepresentable or rejected at construction
- As a developer, the layering contract is enforced by module imports: the unification module
  imports nothing from the other layers, the fact-store module imports only unification, and
  the planner module imports both
- As a developer, the public API is documented and the project passes the project's check,
  test, formatting, and lint gates
- As a developer, any behavioral divergence from the .NET or Rust implementation discovered
  during the port is resolved by fixing the deviating side or by a new/amended ADR, never left
  as silent drift

### Feature: Published Package Carries the Port

The npm package `automated-releases` already publishes ships the real implementation instead of placeholders.

- As a user, installing the TypeScript package from the GitHub Packages feed gives me the
  unification, fact-store, and planner layers with type declarations, usable from
  Node-compatible tooling without a Deno toolchain
- As a user, the package README takes me from install to a first plan on a small worked
  domain
- As a developer, the npm build and the release smoke test continue to pass with the ported
  modules in place, and the package entry point keeps the three-namespace shape the bootstrap
  established

## Capabilities

### New Capabilities

- `typescript-implementation`: the TypeScript implementation of the shared design's current scope (unification, fact store, operator schemas and goals, regressive planner, plan values), judged by the shared scenario corpus, with an idiomatic immutable-value surface and a published npm package

### Modified Capabilities

None.

## Impact

The `typescript/` project (`typescript/src/unification`, `src/fact_store`, `src/planner`, `src/mod.ts`, tests under `typescript/tests`), the shared scenario corpus and fixtures it consumes read-only, and the npm package published by `automated-releases`. New reference doc `docs/reference/typescript-immutable-value-libraries.md`; repo docs stop describing `typescript/` as a skeleton. No shared design, corpus, or other language folder changes.
