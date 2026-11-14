# 11. The PlanT language is a shared contract

Date: 2026-11-13

## Status

Accepted

## Context

A PlanT domain can only be built in host code today. Facts, operator schemas, and goals are
constructed through each language's API, so a domain cannot be kept as a file, shared between a
.NET host and a Rust host, or edited with tooling. The `domain-language` change adds the PlanT
language: a small declarative text format in which one file holds a domain and a problem, which
every implementation loads and writes.

PlanT has three implementations of one design in one repository
([ADR-0004](0004-multi-language-implementations-in-one-repository.md)). A text format read by
three hand-written parsers is exactly the kind of contract that drifts. The repository has seen
this class of divergence before:

- **Positions and string order disagree by default.** .NET and TypeScript strings index UTF-16
  code units, while Rust iterates Unicode scalar values. `planner.md`'s canonical condition order
  exists because the two disagree above the Basic Multilingual Plane.
- **Unicode tables differ by runtime version.** The scenario corpus's term grammar defines an
  identifier as "a letter followed by letters or digits", where "letter" is each runtime's own
  Unicode table. Those tables change between .NET, Rust, and Node releases, so the same file
  could parse differently on two installed toolchains.
- **Prose misses edge cases.** Whether `cost 4.` is a cost of 4 or the start of `4.5`, whether a
  carriage return counts as a column, and which error a parser reports first are the details
  three lexers get subtly different unless shared data pins them.

The forces in play:

- **The terms are flat** ([ADR-0001](0001-lifted-backward-search-over-prolog-style-fact-store.md)).
  The language needs no nested terms, so its grammar can stay small enough to implement by hand
  three times.
- **The core is pure** ([ADR-0003](0003-pure-core-package-imperative-shell-packages.md)). Loading
  and writing are computations over text and values. Reading and writing files belongs to the
  host.
- **Schema registration already collects every error**
  ([ADR-0005](0005-bindable-parameters-and-ungrounded-plan-steps.md)). The language can reuse it
  rather than restate its rules.
- **A new capability releases every language together**
  ([ADR-0007](0007-shared-minor-versions-with-per-language-patch-releases.md)). The language
  ships in all three implementations at the same minor version, so they must agree from the
  first release.

The alternatives considered:

1. **Each implementation defines its own text form.** This is the cheapest start, but a file
   written by one host would not be guaranteed to load in another, which defeats the point of a
   file format.
2. **One parser shared by every implementation**, or parsers generated from one grammar file.
   Either adds a runtime or build dependency that the zero-dependency core packages cannot take,
   and generated parsers still differ in how they count positions and report errors.
3. **One written contract plus shared conformance data.** Each implementation keeps a small
   hand-written lexer and parser. A language-agnostic design document states the grammar, and a
   suite of cases pins every rule that two parsers could read differently. This is how
   `planner.md` and the scenario corpus already bind the planner.

## Decision

We will treat the PlanT language as a shared contract under
[ADR-0004](0004-multi-language-implementations-in-one-repository.md), with the same standing as
`planner.md`, the scenario corpus, and the shared fixtures.

1. **Two artifacts are the contract.** [`docs/designs/language.md`](../designs/language.md)
   states the grammar, the lexical rules, the error kinds and their positions, the document
   value, and the canonical written layout. The conformance cases under
   [`fixtures/language/`](../../fixtures/language/README.md) pin them as data. Every
   implementation's normal test run executes every case.
2. **Divergence is a failing case.** If two implementations disagree on a loaded document, on an
   error's kind, line, or column, or on written text, the disagreeing implementation has a bug.
   It is not a valid variation. The fix adds a conformance case. A change to the grammar, an
   error kind, or the canonical layout is a design change: it amends `language.md` and the
   affected cases, and it needs a new ADR if it changes the meaning of any existing file.
3. **Identifiers are ASCII.** Functors, variable names, operator names, and goal names are an
   ASCII letter followed by ASCII letters, digits, or underscores. Any string constant, including
   non-ASCII text, is written as a quoted string. Unicode identifiers are rejected because
   conformance would then depend on which runtime versions are installed. Widening the set later
   stays backward compatible.
4. **`:-` is reserved for rules.** The token is recognized and rejected with its own error kind,
   so a later change can give it the meaning of a rule without breaking any file. Rules and
   derived predicates, negation, and nested terms each need their own ADR before a change may
   propose them.
5. **The language adds no rules of its own** beyond its syntax and the goal-naming rule. A
   well-formed text loads if and only if the values it denotes are accepted by the
   implementation's own constructors and schema registration. The language is a layer above the
   planner, and nothing below depends on it.

## Consequences

**Positive:**

- A domain can be stored, shared between hosts in different languages, and edited with tooling.
  A file written by any implementation loads in every other.
- The conformance suite makes cross-language agreement checkable by data, as the corpus does for
  the planner. A disagreement found later becomes one more case, not a prose footnote.
- ASCII identifiers make lexing identical on every runtime version, with no Unicode table
  involved.

**Negative / risks:**

- **Three parsers to keep in step.** Every grammar change touches three implementations and the
  shared cases. Mitigation: the grammar is small, and the suite carries a case for every lexical
  rule and every error kind.
- **ASCII-only names exclude some existing domains.** A host with a non-ASCII functor cannot
  write that domain. Mitigation: only names are restricted, the writer reports `unwritableName`
  as a value rather than corrupting output, and widening the identifier set later is backward
  compatible.
- **Reserved words collide with predicate names.** A domain with a predicate named `cost` or
  `needs` cannot be written. Mitigation: the list is short and fixed. A later keyword is added
  only at the start of a clause, where an existing file could have used it only as a
  zero-argument fact or a goal name, and such a change is called out as breaking.
- **"Loads if and only if the API accepts" inherits API differences.** Where the three
  implementations' constructors disagree (for example, on which characters count as whitespace in
  a blank string), the language disagrees with them. Mitigation: such a divergence is an existing
  cross-language bug, fixed under ADR-0004 and pinned by a case.
