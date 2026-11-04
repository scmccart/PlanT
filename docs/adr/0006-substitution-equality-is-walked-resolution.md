# 6. Substitution equality is walked resolution

Date: 2026-09-15

## Status

Accepted

## Context

A substitution is a map from variables to terms, extended only by the unifier. Because the unifier
walks both sides before binding, the *shape* of the map depends on the order in which facts were
unified: binding `?x ↦ ?y` and then `?y ↦ a` leaves a two-hop chain, while binding `?y ↦ a` first
and then unifying `?x` with `?y` binds `?x` directly to the walked `a`. Both maps say the same
thing — `?x` and `?y` are `a` — and every consumer that reads a substitution reads it through
`Walk` or `Apply`, which follow the chain.

The .NET and Rust ports disagree about whether those two maps are *equal*. An executable spike
against both implementations (2026-09-15) established the facts:

- In .NET, `Unify(y, a, Unify(x, y, ∅))` yields `{?x ↦ ?y, ?y ↦ a}` and
  `Unify(x, y, Unify(y, a, ∅))` yields `{?x ↦ a, ?y ↦ a}`. The two compare **unequal** and have
  different hash codes: .NET's `Equals` compares the one-hop binding entries literally.
- In Rust, the same two sequences build the same two maps, and they compare **equal**: Rust's
  `PartialEq` resolves every bound variable through its chain and compares the terminals.

Neither port was wrong against the written design, because the design never chose. The
[unification engine design](../../openspec/changes/archive/2026-07-07-unification-engine/design.md) lists `Substitution` in
its Key Types table as "Bindings `Variable ↦ Term` with walk/apply; structural equality" and says
nothing more; "structural equality" admits both the literal-entry reading .NET took and the
resolved reading Rust took. The same design's decision 6 does guarantee the property that makes
the resolved reading well-defined: `Bind` is reachable only from the unifier and binds only walked
(unbound) variables, so every chain is finite and acyclic and resolution is total. Epic 13
surfaced the disagreement while inspecting both ports during Epic 12's hardening work.

The disagreement matters beyond tidiness. Two substitutions that behave identically under every
public operation but compare unequal break set and dictionary membership for any .NET consumer
keyed on substitutions, and — per [ADR-0004](0004-multi-language-implementations-in-one-repository.md)
— a difference in a contract between ports is a bug requiring a decision record, not a valid
variation. Pinning the contract also needs a home for language-neutral test data that is *not* a
planning scenario: the shared scenario corpus under `corpus/` is loaded wholesale by every
runner as scenarios, and `docs/` is on no language's CI path filter.

## Decision

1. **Substitution equality is walked resolution over the set of bound variables.** Two
   substitutions are equal iff they bind the same set of variables and, for every bound variable,
   following its binding chain to a constant or an unbound variable reaches the same term in
   both. The resolved value of a chain that ends in an unbound variable is **that variable
   itself**. Hence `{?x ↦ ?y, ?y ↦ a}` equals `{?x ↦ a, ?y ↦ a}`; `{?x ↦ ?y}` and `{?x ↦ ?z}`
   (with `?y`, `?z` unbound) are unequal; and `{?x ↦ ?y}` is unequal to the empty substitution,
   because a bound variable never compares equal to an absent one. Any implementation that
   exposes a hash for substitutions must give equal substitutions the same hash. How a port
   computes this — walking on demand, memoizing a resolution pass above some size — is an
   implementation choice recorded in that port's design, not part of this decision.
2. **The prior .NET behavior was a bug, and Rust's reading is adopted.** Design 01 said
   "structural equality" without choosing a reading; the reading under which two substitutions
   that are indistinguishable through `Walk`, `Apply`, and `TryGetBinding` nevertheless differ is
   the wrong one, because it makes equality depend on unification order, which no consumer can
   observe or control. Rust's `PartialEq` is the reference and is unchanged; .NET's `Equals` and
   `GetHashCode` change to match. This is **compatibility-affecting for .NET consumers keyed on
   substitutions**: some comparisons that returned unequal now return equal, so a `HashSet` or
   `Dictionary` that previously held two entries for the same resolved bindings now holds one. No
   public signature changes; `Walk`, `Apply`, `Bind`, and `TryGetBinding` keep their behavior.
3. **ADR-0004's shared-root principle extends to a new `fixtures/` folder.** Alongside `docs/`
   and `corpus/`, `fixtures/` at the repository root holds language-neutral unit-test data that
   every port's test suite consumes — data that pins a contract at a layer below the scenario
   corpus, beginning with `fixtures/unification/substitution-equality.json`. Its format contract
   lives in `fixtures/README.md`. Every language's CI path filter includes `fixtures/**` exactly
   as it includes `corpus/**`, so a fixture change triggers every consumer. Every port consumes
   it, including the future TypeScript port, whose port epic inherits this obligation the same
   way it inherits the corpus.

Alternatives rejected:

- **Adopt .NET's literal-shape reading.** It would require Rust to change a correct,
  order-insensitive comparison to an order-sensitive one and would leave equality dependent on
  an unobservable construction history.
- **Normalize chains at bind time** so the two shapes never arise. That changes how both ports
  store bindings and touches the unifier's hot path to fix a comparison; this decision changes
  only comparison and hashing.
- **Fixture under `corpus/` in an excluded area, or under `docs/`.** Both runners load every
  JSON file under `corpus/` as a scenario, so an excluded area needs a skip rule in each runner
  and an exception in the required-areas meta-test; `docs/` is the design tree and triggers no
  language's CI.

## Consequences

**Positive:**

- Substitution equality is now a defined term of the shared design: substitutions that behave
  the same are the same.
- The two ports agree, and the agreement is checked by shared data rather than by inspection:
  the fixture runs in every language's unit tests, with a required-case list so a port cannot
  silently skip the headline case.
- Language-neutral test data below the scenario level now has a sanctioned home, so the next
  such contract does not reopen the question.

**Negative / risks:**

- **Compatibility.** The .NET change is binary-compatible but behavior-changing for consumers
  keyed on substitutions (Decision 2); this record is its notice.
- Comparing by resolution costs a walk per bound variable rather than a lookup; on long chains a
  naive walk is quadratic. Each port's design owns the mitigation and the measurement that
  justifies it (Rust measured a memoization threshold in Epic 12; .NET's Epic 13 design mirrors
  it with a benchmark). This ADR fixes the contract, not the constant.
- Hash agreement is asserted only where a hash exists. Rust's `Substitution` has no `Hash`
  implementation today and this decision does not add one; the fixture's hash-consistency
  assertion is .NET-only until a port exposes a hash.
- One more shared root to keep straight: `fixtures/` joins `docs/` and `corpus/` in the CI path
  filters and the repository guidance, and a port that reads the corpus but not the fixtures is
  incomplete. The TypeScript port epic must schedule that wiring; it does not get to redecide it.
