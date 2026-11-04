# Proposal: Post-Port Correctness and Hardening

> Formerly Epic 12. Archived as Implemented (2026-09-15).
> **Supersedes**: `operator-schemas-and-goals` (formerly Epic 03) — feature Registration-Time Validation
> **Supersedes**: `scenario-test-corpus` (formerly Epic 06) — feature Corpus Coverage
> **Supersedes**: `rust-port` (formerly Epic 11) — features Unification Engine, Idiomatic Rust Surface
> **Superseded in part by**: `cross-language-equality-and-rendering-parity` (formerly Epic 13) — `Constant::Double` rendering

## Why

Closes the correctness, safety, and coverage gaps the Rust port surfaced in both implementations.
The port put two implementations of the same design side by side for the first time, and the
comparison exposed a shared validation hole that lets a malformed schema reach the search and
fail there, a Rust value type whose invariants can be bypassed, hot paths that do avoidable
work, and behavior the shared corpus does not pin. Every change here is judged by the corpus, so
a fix that lands in one language is a failing test in the other until it lands there too.
Depends on `unification-engine`, `fact-store`, `operator-schemas-and-goals`, `regressive-planner`, `plan-values-and-execution-support`, `scenario-test-corpus` (formerly Epics 01–06), and `rust-port`.

## What Changes

### Feature: Bindable-Parameter Validation

Rejects, at registration, schemas with a parameter that search can never bind.

- As a user, a schema whose parameter appears in no precondition and in no add-list fact (for
  example, only in its delete list) is rejected at registration, because nothing in the search can
  ever choose a value for it. An add-only parameter, bound by regression, is still accepted
- As a user, the rejection names the schema, names the unbindable parameter, and states the fix,
  matching the wording style of the existing validation errors
- As a user, this schema is rejected identically in every implementation: same acceptance
  decision, same diagnostic content
- As a developer, a schema that passes registration but still cannot ground against a specific
  goal never panics or throws: the planning call reports it as a failure value (see
  [ADR-0005](../../../../docs/adr/0005-bindable-parameters-and-ungrounded-plan-steps.md))
- As a developer, the corpus contains cases for the rejection and for the near-miss schemas that
  must still be accepted, so no implementation can pass by over-rejecting

### Feature: Decision Record

Records the validation-rule change as a decision, since it narrows an already-implemented
contract in every language.

- As a developer, an ADR ([ADR-0005](../../../../docs/adr/0005-bindable-parameters-and-ungrounded-plan-steps.md)) states the bindable-parameter rule, why the previous rule was
  insufficient, and that it is a deliberate tightening of what registration accepts
- As a developer, the ADR states the compatibility consequence: schemas that were accepted
  before and would have failed during search are now rejected up front
- As a developer, the epic, design, and plan documents for this work reference that ADR

### Feature: Unbypassable Numeric Constant Invariants

Closes the hole that lets a numeric constant be constructed outside its validating entry point
in the Rust implementation.

- As a user, I cannot construct a floating-point constant that holds a non-finite value or an
  unnormalized negative zero, by any route the public surface offers
- As a user, the validated construction path and its error behavior are unchanged for code that
  already used it
- As a developer, the invariant is enforced by the type's shape rather than by convention, so
  consumers never re-check it
- As a developer, the resulting equality, ordering, and hashing behavior stays identical across
  implementations, as the corpus already requires

### Feature: Hot-Path Efficiency

Removes avoidable per-operation work from three paths the search executes repeatedly.

- As a developer, looking up a schema by name does not allocate on each lookup
- As a developer, comparing two substitutions for equality does not degrade superlinearly as
  binding chains grow
- As a developer, adding a fact to a state does not copy work proportional to the size of the
  matching index bucket beyond what structural sharing requires
- As a developer, each of the three paths has a benchmark showing the before and after figures,
  so the improvement is measured rather than asserted
- As a developer, every equivalent path in the .NET implementation is inspected for the same
  defect and fixed where it is present; where it is absent, that is recorded
- As a developer, all observable behavior is unchanged — these are performance changes only, and
  the corpus proves it

### Feature: Corpus Coverage for Dark Behavior

Pins behavior that the implementations rely on but the shared corpus does not currently exercise.

- As a developer, a scenario asserts that a goal already satisfied by the initial state returns
  the empty plan without expanding any search nodes, so the early-exit cannot silently stop
  being early
- As a developer, a scenario distinguishes the two-phase action cost calculation from the
  alternatives, so a change to when costs are computed fails the corpus
- As a developer, a scenario distinguishes applying deletes before adds from the reverse order,
  using an action whose add and delete lists overlap
- As a user, each of these scenarios fails against a deliberately broken implementation and
  passes against the current one, in every language that runs the corpus

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `operator-schemas`: registration rejects a schema with a parameter that search can never bind
- `regressive-planning`: an ungrounded plan step is a failure value, and an unground solution node does not end the search; an already-satisfied goal expands zero nodes
- `scenario-corpus`: new error and failure kinds, a named cost-function registry, tighter already-satisfied check, and coverage of formerly dark behavior

## Impact

Both the .NET and Rust implementations (`SchemaSet` validation, planner solution extraction, hot paths), both corpus runners, `corpus/FORMAT.md` and the new scenarios, and [ADR-0005](../../../../docs/adr/0005-bindable-parameters-and-ungrounded-plan-steps.md). The Rust `Constant::Double` representation changes to an unbypassable `FiniteDouble` newtype (an idiom-level invariant with no language-agnostic spec change). TypeScript is untouched.
