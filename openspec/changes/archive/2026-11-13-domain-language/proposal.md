# Proposal

## Why

A PlanT domain can only be built in host code today: facts, operator schemas, and goals are
constructed through each language's API, so a domain cannot be kept as a file, shared between a
.NET host and a Rust host, or edited with tooling. The only textual notation is the scenario
corpus's term grammar, which lives in test-only parsers and cannot express every constant the
libraries accept (a string such as `"0042"` or `"Old Tom"` has no written form).

This change adds the **PlanT language**: a small declarative text format, Datalog-shaped, in which
one file holds a domain and a problem. Every implementation loads it and writes it. It is the
foundation the `language-server` change builds on, and its clause shape leaves room for the
language to grow toward logic programming (rules) later.

## What Changes

- **A text format for domains and problems.** A file is a sequence of clauses, each ending in a
  period, with `//` line comments and the extension `.plant`:

  ```text
  // facts
  mature(oak3).
  axeAvailable.

  // operators
  operator ChopLog(?tree) cost 4
      needs mature(?tree), hasAxe
      adds  log(?tree), felled(?tree)
      drops mature(?tree).

  // goals
  ?- hasFirewood.
  ```

- **Facts** are ground clauses. **Operators** are keyword clauses (`operator`, then optional `cost`,
  `needs`, `adds`, `drops` sections). **Goals** are queries (`?- conditions.`); a file with one
  goal may leave it anonymous, and a file with two or more must name every one
  (`warm ?- hasFirewood.`).
- **Variables keep the `?name` form** used across the design, the corpus, and rendered plans.
- **Costs are static numbers**, defaulting to 1 when omitted.
- **Quoted strings** (`"Old Tom"`, `"0042"`) make every string constant writable. A bare
  identifier remains a string, as it is in the corpus term grammar.
- **`:-` is reserved.** It is recognized and rejected, so a later change can give it the meaning of
  a rule without breaking any file.
- **A loader in every implementation**: text in, a document (initial state, validated schema set,
  goals) or errors out. It is pure and does no IO.
- **A writer in every implementation**: a document out to canonical text, quoting a string only
  when it would not read back as itself. Loading written text returns an equal document.
- **Errors are values with a kind and a position.** The first syntax error stops the load. Once a
  file parses, every semantic error is reported together. Positions are 1-based line and column
  counted in Unicode code points.
- **A shared conformance suite** under `fixtures/language/` that every implementation's test suite
  runs: source files with the expected document, the expected canonical text, or the expected
  errors.
- **A design document** (`docs/designs/language.md`) holding the grammar, and **ADR-0011**
  recording the language as a shared cross-language contract.
- Existing rendering (plan displays, diagnostics, `Display`/`ToString`) is unchanged.

## Capabilities

### New Capabilities

- `domain-language`: the PlanT language as a behavioral contract: what a file may contain, what
  loading and writing produce, how errors are reported, and the shared conformance suite every
  implementation passes.

### Modified Capabilities

None. The existing layering requirements (`rust-implementation`, `typescript-implementation`,
`repository-layout`) constrain the unification, fact-store, and planner layers; a new layer above
the planner changes none of them. The scenario corpus format and its term grammar are untouched.

## Impact

**ADRs.** Relies on ADR-0001 (flat terms, one engine), ADR-0003 (pure core, IO in shells),
ADR-0004 (one design, every language), ADR-0005 (collect-all schema validation), and ADR-0007 (a
`feat` releases every language at the same minor). Adds **ADR-0011**: the language's grammar and
conformance suite are a shared contract alongside `planner.md` and the corpus. Supersedes none.

**Code.**

- `rust/`: a new crate above `plant-planner`, with no third-party runtime dependencies.
- `dotnet/`: a new namespace in the core `PlanT` package (it stays dependency-free), new entries
  in its public API file, and a layering rule for the new layer.
- `typescript/`: a new module exported from the package entry point (the package keeps zero
  runtime dependencies), with the layering and surface checks extended.
- `fixtures/language/`: the conformance cases and their format documentation.
- `docs/`: `docs/designs/language.md`, ADR-0011, and a pointer from `planner.md`.

**Release.** A `feat`, so per ADR-0007 every language releases at the next shared minor.

**Out of scope.**

- The language server, editor grammars, and lints (unsupplied or unused predicates, arity
  mismatches): the `language-server` change.
- Rules and derived predicates (`:-`), negation, and nested terms: each needs its own ADR.
- Host cost functions and named cost hooks. An operator with a computed cost is still built in
  host code.
- Predicate declarations. A file loads if and only if the equivalent values are accepted by the
  API.
- Include directives and multi-file documents.
- Planner options and expected outcomes in files. The scenario corpus stays JSON.
- Replacing the scenario runners' test-only term parsers, and changing any existing rendering.
