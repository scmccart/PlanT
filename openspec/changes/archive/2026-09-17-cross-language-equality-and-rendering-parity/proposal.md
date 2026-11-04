# Proposal: Cross-Language Equality and Rendering Parity

> Formerly Epic 13. Archived as Implemented (2026-09-17).
> **Supersedes**: `unification-engine` (formerly Epic 01) — feature
>   Substitutions and Most General Unifier
> **Supersedes**: `fact-store` (formerly Epic 02) — feature
>   Indexed Pattern Queries
> **Supersedes**: `rust-port` (formerly Epic 11) — features Unification Engine, Operator
>   Schemas and Goals (cost rendering), Plan Values and Execution Support

## Why

Closes two cross-language parity gaps between the .NET and Rust implementations found while
inspecting both ports during `post-port-hardening`'s (formerly Epic 12) work. The .NET substitution's equality contract
diverges from Rust's — logically identical bindings compare unequal in .NET when their binding
chains happen to differ in shape — which is a bug in .NET's implementation of an already-shared
contract, not a design choice either side made deliberately; the shared design has never actually
stated which contract "structural equality" means for a substitution, so this epic also pins that
definition so the two ports cannot drift on it again. Separately, the Rust port renders
floating-point constants, and costs, at very large and very small magnitudes as long
plain-decimal literals where .NET switches to scientific notation: both are exact, round-trip
representations of the same value, but they differ textually at magnitudes no everyday scenario
reaches. Depends on `unification-engine`,
`fact-store`, and `scenario-test-corpus` (the .NET substitution and query-match types, and the test conventions this change
extends), `benchmarking-and-performance` (the .NET benchmark suite this change adds to), `rust-port` (the Rust types and
rendering this change changes), and `post-port-hardening` (the numeric-constant and hot-path work this change builds
on).

## What Changes

### Feature: Substitution Equality by Walked Resolution

Fixes .NET's substitution equality to match Rust's: two substitutions are equal when they bind
the same variables to the same resolved values, not when their binding chains have the same
literal shape.

- As a user, two substitutions produced by different unification orders — one that binds a
  variable directly to a constant, another that reaches the same constant through an
  intermediate variable — compare equal in .NET whenever every bound variable resolves to the
  same value in both, matching Rust's existing behavior
- As a user, two substitutions that bind different sets of variables are unequal in .NET, even
  when every variable they share resolves to the same value, matching Rust's existing behavior
- As a user, two substitutions whose binding chains end in different unbound variables are
  unequal in .NET, and neither equals the empty substitution, matching Rust's existing behavior
- As a user, a host that deduplicates or caches by bindings in .NET — a set of query-match or
  goal-satisfaction results, or a dictionary keyed by a substitution — gets the same membership
  and lookup answers Rust already gives for the same bindings
- As a developer, two substitutions that compare equal produce the same hash code, so
  hash-based collections deduplicate and look up correctly under the new definition
- As a developer, comparing two substitutions for equality in .NET does not degrade
  superlinearly as binding chains grow, and comparing two short substitutions — the planner's
  common case — is no slower than before the fix
- As a developer, a .NET benchmark measures substitution equality over a long binding chain and
  over a short substitution, mirroring the Rust benchmark `post-port-hardening` established, so both bounds
  above are recorded as before-and-after figures rather than asserted
- As a developer, Rust's substitution equality is unchanged by this feature — it is the
  reference behavior the .NET fix converges to, not a party to the fix
- As a developer, plans and planning results are unaffected: neither planner compares
  substitutions internally, and a plan's steps are ground facts, so no planning outcome changes
- As a developer, a shared, language-neutral fixture lists pairs of substitutions — built from
  named binding sequences — with the expected equal-or-unequal verdict, covering
  different-shape-same-resolution, different-variable-set, and unbound-terminal cases. Every
  implementation's unit tests read that one fixture, so a future implementation cannot silently
  reintroduce literal-shape comparison. The scenario corpus and its term grammar are not
  extended for this; the check lives beside each language's unification tests

### Feature: Decision Record

Records the equality-contract change as a decision, since it defines a term the shared design
has used without defining, and narrows an already-implemented .NET behavior.

- As a developer, an ADR ([ADR-0006](../../../../docs/adr/0006-substitution-equality-is-walked-resolution.md))
  states that substitution equality is defined by walked resolution over
  the set of bound variables, not by literal one-hop binding shape
- As a developer, the ADR defines the resolved value of a binding chain that ends in an unbound
  variable as that variable itself, so two chains ending in different unbound variables are
  unequal and a bound variable never compares equal to an absent one
- As a developer, the ADR states why the prior .NET behavior was a bug rather than a valid
  reading of the design: the design asserted "structural equality" for substitutions without
  choosing between the two readings, and Rust's existing behavior is the one being adopted as
  the contract
- As a developer, the ADR records that this is a compatibility-affecting fix for .NET consumers
  who relied on set or dictionary membership keyed by substitutions, since some prior comparisons
  that returned unequal now return equal
- As a developer, the shared planner design's description of substitutions points at the ADR
  for its equality contract, and the epic, design, and plan documents for this work reference it

### Feature: .NET-Style Scientific Notation for Rust Doubles

Changes how the Rust implementation renders floating-point constants and costs at very large and
very small magnitudes, so its textual output matches .NET's character for character across the
whole finite range.

- As a user, a floating-point constant with magnitude at or above ten to the seventeenth power,
  or below one ten-thousandth, renders in Rust's textual output — plan-step display and
  diagnostic and error messages — in .NET's scientific notation: the shortest round-trip
  significand, an uppercase `E`, an explicit sign, and an exponent of at least two digits, so
  `1E+17`, `1.5E+20`, `1E-05`, and `1.7976931348623157E+308` read identically in both
  implementations. An ungrounded-plan-step failure's offending-symbol text is not affected: it is
  always a parameter name, never a fact containing a constant
- As a user, a floating-point constant between one ten-thousandth and ten to the seventeenth
  power, and zero, renders exactly as it does today in both implementations, unchanged by this
  feature
- As a user, negative constants follow the same magnitude thresholds as their positive
  counterparts, with a leading minus sign
- As a user, action costs and plan total costs render in Rust's textual output — plan display,
  diagnostics, and cost-validation error messages — under the same thresholds and notation as
  floating-point constants, so a cost reads identically in both implementations at every finite
  magnitude
- As a developer, the rendered text for any finite value still round-trips to the same value it
  represents; only its notation changes
- As a developer, equality, ordering, hashing, and corpus plan-step matching for floating-point
  constants are unaffected, since none of them compare rendered text; the existing corpus proves
  this by passing unedited
- As a developer, a Rust unit test pins the rendered form of representative values on both
  sides of each threshold — including the largest finite double, the smallest positive double,
  and the exact threshold values themselves — so a regression to plain-decimal rendering at
  those magnitudes, or a drift in exponent style, fails. The corpus term grammar is not extended
  to accept exponent notation; the rendering is pinned by per-language tests, not by corpus cases

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `unification`: substitution equality is walked resolution (and equal substitutions hash alike); finite doubles render in one canonical form across implementations
- `fact-store`: query-match bindings compare by the same walked-resolution equality
- `operator-schemas`: costs render in the same canonical form as floating-point constants

## Impact

The .NET `Substitution` equality and hashing, the Rust double and `Cost` rendering (the rendering rule is specified as shared behavior in `unification` and `operator-schemas`, not as a Rust-only spec), a new .NET benchmark, [ADR-0006](../../../../docs/adr/0006-substitution-equality-is-walked-resolution.md), the planner design's Core Model, and a new shared `fixtures/` root folder (with `fixtures/**` added to every language's CI path filter) holding the language-neutral substitution-equality fixture.
