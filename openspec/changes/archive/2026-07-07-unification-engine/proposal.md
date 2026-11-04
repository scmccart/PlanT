# Proposal: Unification Engine

> Formerly Epic 01. Archived as Implemented (2026-07-07).
> **Superseded in part by**: `cross-language-equality-and-rendering-parity` (formerly Epic 13) — the substitution equality contract.

## Why

Per [ADR-0001](../../../../docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md), one unification engine serves both the fact store's queries and the planner's precondition matching. This change delivers the term model and unification machinery that every other layer of PlanT is built on. It has no dependencies on other changes.

## What Changes

### Feature: Term Model

Represents the vocabulary of the system: constants, variables, and flat compound facts.

- As a user, I can express facts as a functor with argument terms, where each argument is a
  constant or a variable — e.g. `mature(?tree)`, `at(agent, camp)`
- As a user, I can express zero-argument (propositional) facts and multi-argument facts
- As a user, I can distinguish ground facts (no variables) from patterns (with variables), and
  the library can tell me which kind a term is
- As a developer, nested compound terms are rejected at construction with a clear error — facts
  are flat by design, so the infinite-term case that requires an occurs check cannot arise
- As a developer, terms are immutable values with structural equality

### Feature: Substitutions and Most General Unifier

Computes bindings that make two terms equal, and applies those bindings to terms.

- As a developer, unifying two terms yields either the most general unifier or a definite failure —
  never a partial or ambiguous result
- As a developer, I can apply a substitution to any term and get the term with its variables
  replaced by their bindings
- As a developer, unification can extend an existing substitution, so bindings accumulate correctly
  across a sequence of matches
- As a developer, the known silent-wrong-answer failure modes of unification (per the
  [Unification reference](../../../../docs/reference/unification.md)) are each covered by a test that would
  catch the bug

### Feature: Standardize-Apart Renaming

Renames a term set's variables to fresh names so independent uses never share bindings.

- As a developer, I can request a standardized-apart copy of a set of terms and get the same
  structure with every variable renamed to a globally fresh name
- As a developer, two standardized-apart copies of the same source never produce colliding
  variable names, even across concurrent planning sessions

## Capabilities

### New Capabilities

- `unification`: the flat term model, substitutions and most general unifier, and standardize-apart renaming

### Modified Capabilities

None.

## Impact

The .NET core (`dotnet/src/PlanT`), the first layer of the strict layering in ADR-0001. Out of scope: the fact store (see `fact-store`), operator schemas, and an occurs check (unrepresentable by construction, per ADR-0001).
