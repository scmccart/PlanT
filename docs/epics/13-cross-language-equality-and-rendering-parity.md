# Epic 13 — Cross-Language Equality and Rendering Parity

> **Status**: Draft
> **Supersedes**: [Epic 01 — Unification Engine](01-unification-engine.md) — feature
>   Substitutions and Most General Unifier
> **Supersedes**: [Epic 02 — Fact Store and Immutable State](02-fact-store.md) — feature
>   Indexed Pattern Queries
> **Supersedes**: [Epic 11 — Rust Port](11-rust-port.md) — features Unification Engine, Plan
>   Values and Execution Support

Closes two cross-language parity gaps between the .NET and Rust implementations found while
building on top of Epic 12's hardening work. The .NET substitution's equality contract diverges
from Rust's — logically identical bindings compare unequal in .NET when their binding chains
happen to differ in shape — which is a bug in .NET's implementation of an already-shared
contract, not a design choice either side made deliberately; the shared design has never actually
stated which contract "structural equality" means for a substitution, so this epic also pins that
definition so the two ports cannot drift on it again. Separately, the Rust port's rendering of
very large floating-point constants differs textually from .NET's: both are exact, round-trip
representations of the same value, but Rust's differs in notation from .NET's at magnitudes no
everyday scenario reaches. Depends on Epics 01, 02, and 06 (the .NET substitution and query-match
types, and the corpus mechanism this epic extends), Epic 11 (the Rust types and rendering this
epic changes), and Epic 12 (the numeric-constant and hot-path work this epic builds on).

## Features

### Feature: Substitution Equality by Walked Resolution

Fixes .NET's substitution equality to match Rust's: two substitutions are equal when they bind
the same variables to the same resolved values, not when their binding chains have the same
literal shape.

- As a user, two substitutions produced by different unification orders — one that binds a
  variable directly to a constant, another that reaches the same constant through an
  intermediate variable — compare equal in .NET whenever every bound variable resolves to the
  same value in both, matching Rust's existing behavior
- As a user, deduplicating goal-satisfaction results or query-match results in .NET no longer
  retains two results that are logically identical, closing the specific defect that motivated
  this feature
- As a developer, two substitutions that compare equal produce the same hash code, so
  hash-based collections (sets, dictionary keys) deduplicate and look up correctly under the new
  definition
- As a developer, a host caching computed values keyed by bindings gets a cache hit in .NET for
  bindings Rust already treats as the same key
- As a developer, comparing two substitutions for equality still does not degrade
  superlinearly as binding chains grow, matching the bound Epic 12 established for this same
  path, measured by the same benchmark
- As a developer, Rust's substitution equality is unchanged by this feature — it is the
  reference behavior the .NET fix converges to, not a party to the fix
- As a developer, plans and planning results are unaffected: neither planner compares
  substitutions internally, and a plan's steps are ground facts, so no planning outcome changes
- As a developer, a shared cross-language check asserts that two substitutions with different
  binding-chain shapes but identical walked resolution are equal in every implementation, so a
  future implementation cannot silently reintroduce literal-shape comparison

### Feature: Decision Record

Records the equality-contract change as a decision, since it defines a term the shared design
has used without defining, and narrows an already-implemented .NET behavior.

- As a developer, an ADR states that substitution equality is defined by walked resolution over
  the set of bound variables, not by literal one-hop binding shape
- As a developer, the ADR states why the prior .NET behavior was a bug rather than a valid
  reading of the design: the design asserted "structural equality" for substitutions without
  choosing between the two readings, and Rust's existing behavior is the one being adopted as
  the contract
- As a developer, the ADR records that this is a compatibility-affecting fix for .NET consumers
  who relied on set or dictionary membership keyed by substitutions, since some prior comparisons
  that returned unequal now return equal
- As a developer, the epic, design, and plan documents for this work reference that ADR

### Feature: Scientific Notation for Large Rust Doubles

Changes how the Rust implementation renders floating-point constants at large magnitudes, so its
textual output stops diverging from .NET's at the point where .NET switches to scientific
notation and everyday values do not.

- As a user, a floating-point constant at a large magnitude renders in scientific notation in
  Rust's textual output — plan-step display and diagnostic and error messages — rather than as a
  long plain-decimal literal. An ungrounded-plan-step failure's offending-symbol text is not
  affected: it is always a parameter name, never a fact containing a constant
- As a user, floating-point constants at everyday magnitudes render exactly as they do today in
  both implementations, unchanged by this feature
- As a developer, the rendered text for any given value still round-trips to the same value it
  represents; only its notation changes
- As a developer, equality, ordering, hashing, and corpus plan-step matching for floating-point
  constants are unaffected, since none of them compare rendered text; the corpus proves this
- As a developer, a test pins the rendered form of representative large-magnitude values so a
  regression to plain-decimal rendering at those magnitudes fails

## Open Points for the Design Phase

- Whether floating-point constants at very small magnitudes (e.g. values below `1e-4`), which
  also diverge textually between the two implementations today, are brought into scope now or
  left for a future epic. This epic's committed scope is large magnitudes only.
- The exact magnitude at which Rust's rendering switches to scientific notation, to match where
  .NET switches.
- Whether the goal is exact textual parity with .NET's exponent style, or scientific notation
  rendered in Rust's own idiomatic style with the residual textual divergence recorded as an
  accepted, documented difference.
- Where in the shared documentation set the walked-resolution definition of substitution
  equality is recorded, and whether the corpus's existing case format can express the
  cross-language equality check this epic asks for or needs a new mechanism.
