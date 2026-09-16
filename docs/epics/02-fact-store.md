# Epic 02 — Fact Store and Immutable State

> **Status**: Implemented
> **Superseded in part by**: [Epic 13 — Cross-Language Equality and Rendering Parity](13-cross-language-equality-and-rendering-parity.md) — feature Indexed Pattern Queries (query-match bindings equality)

Delivers the Prolog-style fact store: PlanT's single state and query engine. A state is an
immutable set of ground facts under the closed-world assumption, and querying it *is*
unification against indexed facts. Depends on Epic 01 (Unification Engine).

## Features

### Feature: Immutable States and Transitions

Represents world state as an immutable set of ground facts, with transitions as set arithmetic.

- As a user, I can create an initial state from a collection of ground facts
- As a user, I can derive a new state by adding and removing facts; the original state is unchanged
- As a user, applying an operator's effects to a state produces `(state − deleteList) ∪ addList`
- As a developer, successive states share structure, so deriving a state is cheap in time and
  memory and discarding one is free (backtracking costs nothing)
- As a developer, states are safe to share across threads without locking
- As a developer, only ground facts can enter a state — a fact containing variables is rejected
  with a clear error

### Feature: Indexed Pattern Queries

Answers pattern queries by unifying against only the facts that could possibly match.

- As a user, I can query a state with a pattern like `mature(?tree)` and enumerate every matching
  fact together with the bindings that make it match
- As a user, I can extend an existing substitution through a query, so conjunctive conditions
  accumulate consistent bindings
- As a developer, facts are indexed by functor so a query touches only same-functor facts, never
  scans the whole store
- As a developer, query results for a ground pattern reduce to a membership check under the
  closed-world assumption: absent means false

### Feature: Host-Controlled Candidate Ordering

Lets the host influence the order in which matching facts are yielded.

- As a user, I can supply an ordering (e.g. nearest-first) that controls which candidate facts a
  query yields first, so downstream search explores the most promising bindings before the rest
- As a developer, ordering affects only enumeration order, never the set of results
