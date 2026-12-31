# rust-implementation Specification

## Purpose
The Rust implementation of the full Planter library, realizing the shared language-agnostic design and judged by the shared scenario corpus, with expected failures as values and layering enforced by the crate graph.

## Requirements

### Requirement: Rust provides the flat term model and unification engine
The Rust implementation SHALL provide immutable constants, variables, and flat facts with structural equality, in which nested compounds are unrepresentable; most-general-unifier computation returning a substitution or a definite failure as a value; substitution application and composition per the design's semantics; and standardize-apart renaming whose fresh variables never collide with those of any other renaming.

#### Scenario: Nested compounds unrepresentable
- **WHEN** a term is constructed
- **THEN** it is a constant or a variable, and a fact's arguments cannot themselves be facts

#### Scenario: Unification outcome as a value
- **WHEN** two facts are unified
- **THEN** the result is either a most general unifier or a definite failure value, never an exception

#### Scenario: Fresh variables never collide
- **WHEN** clauses are standardized apart by independent renamings, including from concurrent threads
- **THEN** all fresh variables are pairwise distinct

### Requirement: Rust provides immutable indexed fact-store states
The Rust implementation SHALL represent state as an immutable set of ground facts with value semantics, derive successors as `(state − deletes) ∪ adds` without mutating the original while sharing structure with the parent, answer pattern queries by unifying only against same-functor facts, and let the host control candidate ordering without affecting the result set or state equality.

#### Scenario: Derive without mutation
- **WHEN** a successor state is derived by adding and deleting facts
- **THEN** the original state is unchanged and untouched index buckets are shared with the successor

#### Scenario: Indexed query
- **WHEN** a state is queried with a pattern
- **THEN** every matching fact is returned with its binding substitution, and a ground pattern reduces to a membership check

#### Scenario: Ordering affects only enumeration order
- **WHEN** the host supplies a candidate ordering
- **THEN** results are yielded in that order but the set of results and state equality are unchanged

### Requirement: Rust validates operator schemas eagerly
The Rust implementation SHALL provide operator schemas with preconditions, add and delete effects, and per-action costs, group them into a schema set that is valid by construction, and reject invalid schemas at registration time with every violation reported and the offending schema identified.

#### Scenario: Registration collects every violation
- **WHEN** a schema set is created from schemas with several different violations
- **THEN** creation fails with all violations, each naming its schema, kind, and a suggested fix

#### Scenario: Valid set needs no re-checking
- **WHEN** a schema set is successfully created
- **THEN** the planner uses it without re-validating schema invariants

### Requirement: Rust plans with sound results
The Rust implementation SHALL return, for an initial state, schema set, goal, and planning strategy, either a plan whose actions achieve the goal or a definite failure value; SHALL reject action orderings whose effects would undo previously achieved goals; and SHALL be a pure computation in which identical inputs yield identical results.

#### Scenario: Worked firewood example
- **WHEN** the firewood problem from the planner design is planned with `backward` and the design's candidate ordering
- **THEN** the plan is `GetAxe → ChopLog(oak3) → MakeFirewood(oak3)` at total cost 7

#### Scenario: Interference rejected
- **WHEN** an ordering would let a later step clobber an achieved goal
- **THEN** that ordering is pruned and the returned plan is sound

#### Scenario: Determinism
- **WHEN** the same problem is planned twice
- **THEN** the two results are identical

### Requirement: Rust bounds the search and reports failure as values
The Rust implementation SHALL let the host bound node expansions, plan length, and time and SHALL support cancellation; when a bound trips or the goal is unsolvable it SHALL return a failure value carrying diagnostics (such as nodes expanded and which bound tripped), and SHALL NOT panic or hang on any expected failure path.

#### Scenario: Bound tripped
- **WHEN** the iteration limit is reached before a plan is found
- **THEN** a failure value naming the tripped bound and carrying diagnostics is returned

#### Scenario: Cancelled search
- **WHEN** the search is cancelled before it starts
- **THEN** a cancellation failure is returned

#### Scenario: No panics on expected failures
- **WHEN** unification fails, a schema is invalid, or a plan step is inapplicable
- **THEN** the failure is returned as a value in the language's idiomatic error style

### Requirement: Rust exposes plans as inspectable, simulable values
A returned plan SHALL be a data value inspectable step by step (actions, bindings, costs) without execution; the implementation SHALL simulate it against a state to produce the resulting states or a definite report of the first failing step, and validate it against a possibly changed state without mutating the plan or the state.

#### Scenario: Simulation failure
- **WHEN** a plan is simulated against a state in which a step's preconditions are not met
- **THEN** the first failing step and its missing preconditions are reported

#### Scenario: Validation against changed state
- **WHEN** a plan is validated against a changed state
- **THEN** the result states whether the plan is still valid, its preconditions are unmet, or its goal is unsatisfied

### Requirement: Rust is judged by the shared scenario corpus
The Rust test suite SHALL consume the shared corpus files from their root-level location without copying or transforming them, execute every case class, fail a case as a test naming that case, and fail loudly on any file it cannot parse or does not support rather than skipping it. The implementation SHALL pass the full corpus.

#### Scenario: Full conformance
- **WHEN** the Rust corpus runner executes
- **THEN** every corpus case passes, establishing parity with the .NET implementation

#### Scenario: Malformed case fails loudly
- **WHEN** a corpus file is malformed or uses an unsupported feature
- **THEN** its trial fails with a message naming the file and the rule violated, and is never silently skipped

#### Scenario: Divergence is never silent
- **WHEN** a behavioral divergence from the .NET implementation is found
- **THEN** it is resolved by fixing the deviating side or by a new or amended decision record

### Requirement: Rust layering is enforced by the crate graph
The unification crate SHALL depend on nothing, the fact-store crate only on unification, and the planner crate on both. The public API SHALL be documented, and the workspace SHALL pass the build, test, lint, and formatting gates.

#### Scenario: Crate dependencies
- **WHEN** the workspace crate dependencies are inspected
- **THEN** they match the layering contract exactly

#### Scenario: Quality gates
- **WHEN** the build, test, lint (warnings denied), and format-check commands run
- **THEN** all pass

### Requirement: The Rust planner conforms to the current planning capabilities
The Rust planner SHALL realize the language-agnostic regressive-planning capability in full: it SHALL discharge every open condition an operator instance achieves (step reuse), and SHALL prune an ordering through the complete clobber check only when a delete effect must denote a protected or open condition, recording a constraint otherwise. The shared scenario corpus SHALL pin this conformance.

#### Scenario: Step reuse
- **WHEN** one operator instance achieves several open conditions
- **THEN** a single step discharges them all and the plan the design recovers through step reuse is found

#### Scenario: A possible clobber constrains instead of pruning
- **WHEN** a delete effect could, but need not, denote a protected or open condition
- **THEN** the branch survives under a recorded constraint, and any plan it yields is sound

#### Scenario: Corpus pins conformance
- **WHEN** the Rust corpus runner executes the step-reuse and constraint scenarios
- **THEN** each passes, including every nodes-expanded pin

### Requirement: Rust exposes a lossless syntax tree for tooling
The Rust language layer SHALL provide a public syntax API that turns any text into a tree holding every clause in source order. Each token SHALL carry its start and end position and byte range, and every comment and whitespace run SHALL be kept, so that concatenating the tree's text reproduces the input exactly. The API SHALL be documented as Rust-only tooling, outside the shared language contract.

#### Scenario: Lossless on the conformance sources
- **WHEN** the source of every load case in `fixtures/language/` is parsed into a tree
- **THEN** concatenating the tree's text gives back that source byte for byte, including its comments and line endings

#### Scenario: Spans locate terms and variables
- **WHEN** `operator ChopLog(?tree) needs mature(?tree).` is parsed
- **THEN** the tree holds the operator's name, its parameter `?tree`, its `needs` section, the term `mature(?tree)`, and that term's `?tree`, each with the position and byte range it occupies in the text

### Requirement: The Rust parser recovers per clause
After a syntax error, the Rust parser SHALL keep the partly parsed clause in the tree with its error, resume at the token after the next period outside a quoted string, and record the first syntax error of each later clause that has one. Parsing SHALL terminate and SHALL NOT panic on any input.

#### Scenario: Two broken clauses and a good one
- **WHEN** a text holds `mature(?x).`, then `tree(oak).`, then `operator 3.`
- **THEN** the tree holds three clauses, a `nonGroundFact` error on the first and an error at the `3` on the third, and no error on `tree(oak).`

#### Scenario: Arbitrary input
- **WHEN** any text is parsed, including unterminated quotes, lone punctuation, astral characters, and a text with no period at all
- **THEN** parsing returns a tree without panicking, and the tree's text reproduces the input

### Requirement: Loading is built on the syntax tree with unchanged results
The Rust loader SHALL derive its result from the syntax tree: when the tree records a syntax error, loading SHALL fail with the tree's first error, which is exactly the error the loader reported before this requirement; otherwise the tree's values SHALL go through the semantic phase unchanged. Every load and write result SHALL stay as it was.

#### Scenario: The conformance suite is untouched
- **WHEN** the Rust test run executes every case in `fixtures/language/`
- **THEN** every case passes without any change to the cases or their expectations

#### Scenario: The loader's error is the tree's first
- **WHEN** a text with several broken clauses is loaded, and is also parsed into a tree
- **THEN** the load fails with exactly one error, equal in kind and position to the first error the tree records
