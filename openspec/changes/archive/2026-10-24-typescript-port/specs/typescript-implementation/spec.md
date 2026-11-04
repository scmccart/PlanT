# Spec Delta

## Purpose
The TypeScript implementation of the shared PlanT design: unification, fact store, operator schemas, regressive planner, and plan values in an idiomatic immutable-value surface, judged by the shared scenario corpus and published as an npm package.

## ADDED Requirements

### Requirement: Unification engine over flat terms
The TypeScript implementation SHALL provide terms (constants, variables, flat compound facts) as immutable values with structural equality in which nested compounds are unrepresentable and numeric constants reject NaN and infinities; and SHALL compute the most general unifier of two terms as a substitution or a definite failure value.

#### Scenario: Nested compound unrepresentable
- **WHEN** a term with a nested compound is constructed
- **THEN** the type shape does not admit it

#### Scenario: Unification failure is a value
- **WHEN** two terms that cannot unify are unified
- **THEN** a definite failure value is returned and nothing is thrown

### Requirement: Substitution equality and standardize-apart
Two substitutions SHALL be equal exactly when they resolve every variable to the same walked result, and clauses SHALL be standardized apart with fresh variables that never collide with those of any other renaming.

#### Scenario: Substitution equality by walked resolution
- **WHEN** two substitutions bind variables through different chains that resolve to the same results
- **THEN** they are equal

#### Scenario: Fresh variables never collide
- **WHEN** many clauses are standardized apart
- **THEN** no two renamings share a variable

### Requirement: Rendering parity with other implementations
The TypeScript implementation SHALL render terms, constants, and costs to text identically to the .NET and Rust implementations, including scientific notation for very large and very small doubles.

#### Scenario: Rendering parity
- **WHEN** a very large or very small double is rendered
- **THEN** the text equals the .NET and Rust rendering, in scientific notation

### Requirement: Fact store with immutable indexed states
The TypeScript implementation SHALL provide immutable states of ground facts with structural equality, derivation of successor states by `(state − deletes) ∪ adds` without mutating the original and with structural sharing, pattern queries returning every matching fact with its binding substitution through indexing that avoids a full scan, and host-controlled candidate ordering that affects only enumeration order.

#### Scenario: Derive a successor state
- **WHEN** facts are added and deleted from a state
- **THEN** a new state reflects the change, the original is unchanged, and unchanged parts are shared

#### Scenario: Pattern query
- **WHEN** a state is queried with a term pattern
- **THEN** every matching fact is returned with its binding substitution

#### Scenario: Ordering does not change results
- **WHEN** a candidate ordering is supplied
- **THEN** the yield order changes but the set of results does not

### Requirement: Operator schemas validated at registration
The TypeScript implementation SHALL let users define operator schemas with preconditions, add and delete effects, and a per-action cost, SHALL group them into a schema set that rejects invalid schemas at registration with a diagnostic identifying the offending schema (including the bindable-parameter rule), and SHALL guarantee that a successfully constructed schema set is valid so the planner never re-checks it. Goals SHALL be sets of positive literals.

#### Scenario: Invalid schema rejected at registration
- **WHEN** a schema with a parameter that no effect or precondition can bind is registered
- **THEN** registration fails with a diagnostic naming the schema, and planning is never reached

### Requirement: Regressive planner returns sound plans or failure values
The TypeScript implementation SHALL plan by lifted backward A* from an initial state, schema set, and goal, returning a plan whose actions achieve the goal or a definite failure value; SHALL discharge every open condition an operator instance achieves (step reuse); SHALL reject an ordering through the complete clobber check with nogoods only when a delete effect must denote a protected or open condition; and SHALL be a pure computation in which identical inputs yield identical results.

#### Scenario: Plan found
- **WHEN** a reachable goal is planned
- **THEN** the result is a plan whose actions achieve the goal

#### Scenario: Step reuse
- **WHEN** one operator instance achieves several open conditions
- **THEN** a single step discharges them all and the plan the design recovers through step reuse is found

#### Scenario: Determinism
- **WHEN** the same inputs are planned twice
- **THEN** the results are identical

### Requirement: Search bounds trip as failure values
The planner SHALL honor host-set bounds (node expansions, cost limits, timeout) by returning a failure value carrying diagnostics rather than throwing or hanging.

#### Scenario: Bound tripped
- **WHEN** a node-expansion or cost bound is exceeded
- **THEN** a failure value reports the tripped bound and nodes expanded, and nothing is thrown

### Requirement: Plans are inspectable values with simulate and validate
A returned plan SHALL be an immutable value inspectable step by step (actions, bindings, costs); simulating a plan against a state SHALL yield the resulting states or a definite report of the first step that fails to apply; validating a plan against a possibly changed state SHALL report whether it still achieves the goal; and neither operation SHALL mutate the state or the plan.

#### Scenario: Simulate failure
- **WHEN** a plan is simulated against a state where a step's preconditions do not hold
- **THEN** the report identifies the first step that fails to apply

#### Scenario: Validate against changed state
- **WHEN** a plan is validated against a changed state
- **THEN** the result states whether the plan still achieves the goal

### Requirement: Scenario corpus conformance
The TypeScript test suite SHALL run every case of the shared scenario corpus and the shared fixtures directly from their root-level location without copying or transforming them, SHALL report a failing case as a failing test naming the case, SHALL fail loudly rather than skip any case it cannot parse or does not support, and SHALL agree with the .NET and Rust implementations on every case.

#### Scenario: Full corpus passes
- **WHEN** the TypeScript suite runs
- **THEN** every corpus case and fixture passes

#### Scenario: Malformed case fails loudly
- **WHEN** a corpus file cannot be parsed or uses an unsupported feature
- **THEN** a test fails rather than the case being skipped

### Requirement: Failures are values and values are immutable
Expected failures (unification failure, planning failure, invalid schemas, inapplicable plan steps) SHALL be returned as values in a discriminated-union result style, and the library SHALL NOT throw on any expected failure path; terms, states, plans, and results SHALL be immutable values reported read-only by the type system, with illegal shapes unrepresentable or rejected at construction.

#### Scenario: No throw on expected failure
- **WHEN** any expected failure path is exercised
- **THEN** a failure value is returned and no exception escapes

### Requirement: Layering enforced by module imports
The unification module SHALL import nothing from the other layers, the fact-store module SHALL import only unification, and the planner module SHALL import both, and a check SHALL fail when a layer imports upward.

#### Scenario: Upward import detected
- **WHEN** the unification module imports from the fact store or planner
- **THEN** the layering check fails

### Requirement: Public API documented and quality gates pass
The public API SHALL be documented and the TypeScript project SHALL pass its check, test, formatting, and lint gates, with any behavioral divergence from the .NET or Rust implementation resolved by fixing the deviating side or by a new or amended ADR, never left as silent drift.

#### Scenario: Gates pass
- **WHEN** the project's check, test, formatting, and lint gates run
- **THEN** all pass

#### Scenario: Divergence resolved
- **WHEN** a behavioral divergence from another implementation is found
- **THEN** it is resolved by a fix or an ADR rather than left in place

### Requirement: Published package carries the port
The published npm package SHALL ship the unification, fact-store, and planner layers with type declarations, usable from Node-compatible tooling, with an entry point keeping the three-namespace shape, a README taking a user from install to a first plan on a small worked domain, and an npm build and release smoke test that pass with the ported modules in place.

#### Scenario: Install and plan
- **WHEN** a user installs the package from the GitHub Packages feed and follows the README
- **THEN** they obtain a first plan on the worked domain

#### Scenario: Entry point shape
- **WHEN** a consumer imports the package entry point
- **THEN** it exposes the `unification`, `factStore`, and `planner` namespaces with type declarations
