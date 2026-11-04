# fact-store Specification

## Purpose
The Prolog-style fact store: immutable ground-fact states with set-arithmetic transitions, functor-indexed pattern queries by unification, and host-controlled candidate ordering.

## Requirements

### Requirement: States are immutable sets of ground facts
The system SHALL represent world state as an immutable set of ground facts under the closed-world assumption, and SHALL reject any fact containing variables from entering a state.

#### Scenario: Create an initial state
- **WHEN** a state is created from a collection of ground facts
- **THEN** it contains exactly those facts

#### Scenario: Variable-bearing fact rejected
- **WHEN** a fact containing a variable is offered to a state
- **THEN** it is not admitted, because only ground facts can enter a state

### Requirement: Transitions are set arithmetic
Deriving a state SHALL leave the original unchanged, and applying effects SHALL produce `(state − deleteList) ∪ addList`.

#### Scenario: Derive by adding and removing
- **WHEN** facts are added to or removed from a state
- **THEN** a new state reflects the change and the original state is unchanged

#### Scenario: Apply operator effects
- **WHEN** a delete list and an add list are applied to a state
- **THEN** the result equals the state minus the deletes, unioned with the adds

### Requirement: States share structure and are thread-safe
Successive states SHALL share structure so derivation is cheap and discarding is free, and states SHALL be safe to share across threads without locking.

#### Scenario: Concurrent use
- **WHEN** many threads query and derive from the same shared state
- **THEN** each observes consistent results without locking

### Requirement: Pattern queries enumerate matches with bindings
The system SHALL answer a pattern query by enumerating every matching fact together with the bindings that make it match, optionally extending a caller-supplied substitution. The bindings of a match SHALL compare by the same walked-resolution equality as any other substitution, so a host that deduplicates or caches by bindings gets the same membership and lookup answers in every implementation.

#### Scenario: Enumerate matches
- **WHEN** a state is queried with `mature(?tree)`
- **THEN** every `mature` fact is yielded with the binding for `?tree`

#### Scenario: Conjunctive accumulation
- **WHEN** a query is run with an existing substitution
- **THEN** only matches consistent with those bindings are yielded, and the bindings are extended

#### Scenario: Equal bindings deduplicate
- **WHEN** two query matches carry bindings that resolve every bound variable to the same value through differently shaped binding chains
- **THEN** their bindings compare equal and a set keyed by bindings holds one entry

### Requirement: Queries use a functor index
Queries SHALL touch only facts sharing the pattern's functor and arity, and a ground pattern SHALL reduce to a membership check where absence means false.

#### Scenario: Index discipline
- **WHEN** a pattern is queried
- **THEN** only same-functor, same-arity facts are examined

#### Scenario: Ground pattern
- **WHEN** a ground pattern is queried and the fact is absent
- **THEN** no match is yielded

### Requirement: Candidate ordering is host-controlled and result-neutral
The host SHALL be able to supply an ordering that controls which candidates a query yields first, and ordering SHALL affect only enumeration order, never the set of results.

#### Scenario: Custom ordering
- **WHEN** a reversing ordering is supplied
- **THEN** the yield order reverses but the set of matches is identical

#### Scenario: Per-call override
- **WHEN** a per-call ordering and a state default ordering both exist
- **THEN** the per-call ordering wins
