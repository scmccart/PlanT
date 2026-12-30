# Shared Fixtures

This folder holds **language-neutral unit-test data** that every Planter implementation's test
suite consumes, alongside `docs/` (the design contract) and `corpus/` (the scenario corpus).
Where a corpus scenario pins a whole planning problem end to end, a fixture pins a contract at a
layer *below* the planner — beginning with substitution equality. [ADR-0006](../docs/adr/0006-substitution-equality-is-walked-resolution.md)
authorizes the folder and records the obligation: every port, including the future TypeScript
port, runs every fixture, and every language's CI path filter includes `fixtures/**` exactly as
it includes `corpus/**`.

This document is written for a contributor adding a case — you should not need to read unifier
source to author one. Each fixture file has its own section below, except the language
conformance suite under `language/`, which is large enough to carry its own README (see
[`language/`](#language) below).

## `unification/substitution-equality.json`

Pins [ADR-0006](../docs/adr/0006-substitution-equality-is-walked-resolution.md): two substitutions
are equal iff they bind the same set of variables and every bound variable *resolves* to the
same term in both. The fixture makes that a shared verdict rather than a per-language reading.

### Fixture shape

```json
{
  "cases": [
    {
      "name": "different-shape-same-resolution",
      "left":  [ { "variable": "x", "term": { "variable": "y" } },
                 { "variable": "y", "term": { "string": "a" } } ],
      "right": [ { "variable": "y", "term": { "string": "a" } },
                 { "variable": "x", "term": { "variable": "y" } } ],
      "equal": true
    }
  ]
}
```

| Field | Type | Required | Meaning |
|---|---|---|---|
| `name` | string | yes | The case's identity; every failure names it. Unique within the file. |
| `left` | entry[] | yes | The binding sequence that builds the left substitution. May be empty (the empty substitution). |
| `right` | entry[] | yes | The binding sequence that builds the right substitution. May be empty. |
| `equal` | bool | yes | The expected result of the language's structural equality (`Equals` in .NET, `==` in Rust). |

Unknown properties at any level are rejected, as in the corpus.

### Entry shape

An entry is one `{ "variable": name, "term": term }` pair. `variable` is a **bare** name without
the `?` sigil (`"x"`, not `"?x"`); the runner wraps it as a variable. A term is an object with
**exactly one** of five keys, so no language needs a term-grammar parser — each side deserializes
with its ordinary JSON library:

| Term | Example | Meaning |
|---|---|---|
| `variable` | `{ "variable": "y" }` | A variable, again a bare name. |
| `string` | `{ "string": "a" }` | A string constant. |
| `long` | `{ "long": 42 }` | A 64-bit integer constant. |
| `double` | `{ "double": 4.5 }` | A finite double constant. `42` and `42.0` are different constants. |
| `bool` | `{ "bool": true }` | A boolean constant. |

### How a side is built

Each sequence is applied **in order through the public term unifier**, starting from the empty
substitution: entry *i* is `unify(Variable(variable), term, θᵢ₋₁)`. The unifier walks both sides
before binding and binds *walked-left ↦ walked-right*, so the same sequence builds the same map
in every port, and the **shape of the map is a consequence of unification order** — exactly the
divergence ADR-0006 settles. In the example above, `left` leaves the chain `{?x ↦ ?y, ?y ↦ a}`,
while `right` binds `?y ↦ a` first, so `?x` then unifies against the walked `a` and binds
directly: `{?x ↦ a, ?y ↦ a}`.

To build a long chain `?v0 ↦ ?v1 ↦ … ↦ a`, list the entries **oldest-first** (`v0 ↦ ?v1` before
`v1 ↦ ?v2`, and so on), so each right-hand variable is still unbound when it is stored. Listing
them newest-first walks every right-hand side straight through to `a` and collapses the chain
into one-hop bindings.

**Any unification failure while building a side is a fixture error**, reported with the case
name; it never yields a verdict (see the Contract below).

### Required cases

Every implementation's fixture test fails if any of these names is absent, mirroring the corpus's
required-areas meta-test, so a port cannot silently skip the headline case:

| Name | Pins |
|---|---|
| `different-shape-same-resolution` | `{?x ↦ ?y, ?y ↦ a}` equals `{?x ↦ a, ?y ↦ a}` — ADR-0006's headline case. |
| `same-bindings-different-order` | Insertion order never matters. |
| `different-variable-sets` | Different bound-variable sets are unequal. |
| `unbound-terminals-differ` | `{?x ↦ ?y}` and `{?x ↦ ?z}` with both unbound are unequal. |
| `bound-versus-empty` | `{?x ↦ ?y}` is unequal to the empty substitution. |
| `long-chain-different-shapes` | More than 32 bindings on both sides, one side a single chain, the other every variable bound directly; equal. Exercises every port's memoized comparison path on shared data. |
| `different-constants` | Same variable, different resolved constants; unequal. |

The fixture also carries a few non-required cases: `same-unbound-terminal-through-different-chains`
(two chains resolving to the same unbound variable), `typed-constants-agree` (long, double, and
bool constants bound through chains of different shape, so every term type appears in shared
data), and `long-versus-double-differ` (`42` and `42.0` are different constants). Additional
cases are welcome; adding one is a data change only.

### Contract

What every implementation's fixture test asserts. Rust's `Substitution` exposes no hash, so the
hash requirement binds .NET only (ADR-0006, Consequences).

#### Requirement: Substitution equality is walked resolution

Every implementation SHALL treat two substitutions as equal iff they bind the same set of
variables and every bound variable resolves, by following its binding chain to a constant or an
unbound variable, to the same term in both.

##### Scenario: Different chain shapes, same resolution
- GIVEN `{?x ↦ ?y, ?y ↦ a}` built by unifying `?x` with `?y` then `?y` with `a`
- AND `{?x ↦ a, ?y ↦ a}` built by unifying `?y` with `a` then `?x` with `?y`
- WHEN the two are compared for equality
- THEN they are equal

##### Scenario: Chains ending in different unbound variables
- GIVEN `{?x ↦ ?y}` and `{?x ↦ ?z}` with `?y` and `?z` unbound
- WHEN compared
- THEN they are unequal

##### Scenario: A bound variable versus an absent one
- GIVEN `{?x ↦ ?y}` and the empty substitution
- WHEN compared
- THEN they are unequal

#### Requirement: Equal substitutions hash alike

An implementation that exposes a hash for substitutions SHALL give equal substitutions the same
hash.

##### Scenario: Hash agreement in .NET
- GIVEN the two substitutions of "Different chain shapes, same resolution"
- WHEN `GetHashCode()` is taken on each
- THEN the values are identical

#### Requirement: The fixture is built through the public unifier

Every implementation's fixture test SHALL build each case side by unifying the listed
variable–term pairs in order from the empty substitution, and SHALL fail the case if any
unification fails.

##### Scenario: A malformed case cannot pass silently
- GIVEN a case whose `left` sequence unifies `?x` with `a` and then `?x` with `b`
- WHEN the fixture test runs
- THEN it fails naming that case, regardless of the `equal` field

#### Requirement: Required cases are present

Every implementation's fixture test SHALL fail if any required case name listed in this document
is absent from the fixture.

## Where the runners live

- .NET: `dotnet/tests/Planter.Tests`, which links the fixture into the test output the way the
  corpus is linked.
- Rust: `rust/crates/planter-unification/tests/substitution_equality_fixture.rs`, which resolves
  the fixture as `CARGO_MANIFEST_DIR/../../../fixtures`.
- TypeScript: to be wired by the TypeScript port epic, which inherits this obligation from
  ADR-0006 the same way it inherits the corpus.

## `language/`

The conformance suite for the Planter language ([`docs/designs/language.md`](../docs/designs/language.md),
[ADR-0011](../docs/adr/0011-plant-language-is-a-shared-contract.md)). Unlike the fixture above, it
pins a layer *above* the planner. It is a folder of cases rather than one file: `load/` holds
`.plant` sources with their expected document or errors, and `write/` holds documents with their
expected text or write failure. [`language/README.md`](language/README.md) specifies the case
format. Every implementation runs every case, under the same obligation ADR-0006 sets for the
fixture above.
