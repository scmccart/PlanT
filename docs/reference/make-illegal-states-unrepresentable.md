# Make Illegal States Unrepresentable

**Document Type**: General Reference (Theory)  
**Last Updated**: 2026-07-04

## Purpose

This document explains a design tactic: choose data representations so that invalid values
**cannot be constructed at all**, making validity a property of the type system rather than of
runtime discipline. It is a companion to
[Imperative Shell, Functional Core](imperative-shell-functional-core.md) (which assumes a core
operating on trusted values) and [Railway-Oriented Programming](railway-oriented-programming.md)
(which shapes the boundaries where untrusted data is turned into trusted values).

Like the other references, this document is theory only — independent of any specific engine or
implementation.

---

## Table of Contents

- [The Idea](#the-idea)
- [Names and Lineage](#names-and-lineage)
- [The Enforcement Ladder](#the-enforcement-ladder)
- [Rung 1 — Structural Unrepresentability](#rung-1--structural-unrepresentability)
- [Rung 2 — Validated Construction ("Parse, Don't Validate")](#rung-2--validated-construction-parse-dont-validate)
- [Rung 3 — Proof-Carrying Wrappers for Compound Invariants](#rung-3--proof-carrying-wrappers-for-compound-invariants)
- [Why It Pairs with Immutability](#why-it-pairs-with-immutability)
- [Relation to FCIS and ROP](#relation-to-fcis-and-rop)
- [Costs and Limits](#costs-and-limits)
- [References](#references)

## The Idea

Most defensive code exists because a type admits values its consumers cannot handle: the string
that might be empty, the number that might be negative, the pair of fields where only certain
combinations make sense. The conventional response is to **validate at use**: every consumer
checks, and a missed check becomes a bug that surfaces far from its cause — often as a silent
wrong answer rather than an error.

The tactic inverts this: **design the type so the invalid value has no encoding.** If a cost can
never be negative, don't pass `double` and check everywhere — define a `Cost` type that cannot
hold a negative number. If a data structure must not nest, don't check for nesting — define its
argument type so nesting is not expressible. The compiler then enforces, at every call site and
forever, what runtime checks enforce only where someone remembered to write them.

```plaintext
validate-at-use:      value flows freely; every consumer re-checks; a missed check = latent bug
unrepresentable:      the check happens zero times (shape) or once (construction);
                      after that, possession of the value IS proof of its validity
```

## Names and Lineage

The tactic travels under several names, emphasizing different aspects:

- **"Make illegal states unrepresentable"** — the slogan, coined by **Yaron Minsky** (Jane
  Street) in his *Effective ML* lectures (~2010) and spread through *Real World OCaml*. The
  original setting is OCaml's algebraic data types: model the state space with sums and products
  so the impossible combinations simply do not exist.
- **"Designing with types" / type-driven design** — **Scott Wlaschin**'s F# formulation (the
  *fsharpforfunandprofit* series and *Domain Modeling Made Functional*), which develops the
  tactic into a domain-modeling method: single-case wrapper types, choice types instead of flags,
  and constrained construction.
- **"Parse, don't validate"** — **Alexis King**'s (2019) name for the construction-time half:
  a boundary should not *check* input and pass the original weak type onward (validation); it
  should *convert* input into a more precise type that could not have been produced if the check
  had failed (parsing). The type system then remembers what was checked, so the question never
  needs re-asking.
- **"Smart constructor"** — Haskell folklore for the mechanism: hide the raw constructor, expose
  a factory that enforces the invariant, and the module boundary guarantees every value in
  circulation passed through it.

These are one idea at different altitudes: Minsky names the goal, Wlaschin the design method,
King the boundary discipline, and the smart constructor the implementation device.

## The Enforcement Ladder

Invariants can be enforced at four levels. Prefer the highest rung the invariant allows; each
step down trades compile-time certainty for runtime checking.

| Rung | Mechanism | The invariant is enforced… | Example |
|---|---|---|---|
| 1 | **Shape** — the type has no encoding of the illegal case | by the compiler, everywhere, always | a tree type whose leaves structurally cannot contain trees; a non-empty list type |
| 2 | **Validated construction** — the only constructor checks once | once per value, at birth | a `Cost` that rejects negatives; an `EmailAddress` that rejects malformed strings |
| 3 | **Proof-carrying wrapper** — a whole collection is parsed into a certifying type | once per aggregate, at the boundary | a "validated ruleset" type that is the only accepted input to the engine |
| 4 | **Consumer-side checks** — every use re-validates | wherever someone remembered | `if (cost < 0) throw` scattered through the call graph |

Rung 4 is what the ladder exists to eliminate. It is listed because it is the default state of
code, not because it is ever the goal.

## Rung 1 — Structural Unrepresentability

The strongest form needs no checks at all: pick constructors (in the algebraic sense — the cases
and fields of the type) such that illegal values are outside the type's value space.

Classic moves:

- **A sum type instead of flag + optional fields.** `Connected(session)` | `Disconnected(reason)`
  cannot express "disconnected but with a live session", which the record
  `{connected: bool; session: Session?}` happily allows.
- **Restrict the recursive position.** If terms must be flat, let a compound's arguments range
  over a type that has no compound case. Nesting is then not "rejected" — it is unwritable.
- **Split a type into peers.** Where some operations require a stronger guarantee (say,
  groundness — no variables), a distinct type for the guaranteed case turns "caller must ensure"
  into a signature: functions demanding the guarantee accept only the stronger type.
- **Type-distinct provenance.** When two families of values must never collide (user-created vs.
  machine-generated identifiers), encode the family in the type or in a field only the machine
  can set, instead of reserving lexical conventions that a runtime check must police.

## Rung 2 — Validated Construction ("Parse, Don't Validate")

Some invariants are about the *value*, not the shape — non-negativity, non-emptiness, a format.
These cannot be expressed structurally in mainstream type systems, but they can be checked
**exactly once**, in the only constructor, after which the type carries the proof:

```plaintext
Cost:
  construct(x): if x < 0 or not finite(x) → error at the construction site
                else → a Cost wrapping x

  every function downstream takes Cost, not a raw number:
  no consumer checks anything, and none CAN receive an invalid amount
```

Two properties make this more than a style preference:

- **Failure surfaces at the source.** The error is raised where the bad value is *made* — in the
  code that owns the bug, with its stack in view — not deep inside an algorithm that happened to
  consume it later.
- **The signature is documentation.** `f(Cost)` says what `f(double)` plus a comment cannot
  enforce.

King's formulation sharpens the boundary rule: a checking function that returns the *same* type
it received (or a boolean about it) throws the knowledge away — the caller's types are no
stronger after the check than before, so the check will be repeated or forgotten. Return the
**more precise type** instead.

## Rung 3 — Proof-Carrying Wrappers for Compound Invariants

Some invariants span many values at once: uniqueness of names across a collection, references
that must resolve, fields of one item constrained by fields of another. No constructor of the
*item* type can see enough to enforce them.

The move is the same one level up: parse the whole aggregate into a wrapper type whose existence
certifies the invariant, and make that wrapper the only accepted input downstream:

```plaintext
parse(items) → Ok(ValidatedSet)   — every cross-item rule verified, all violations reported
             | Error(findings)    — the aggregate never comes into being

engine(ValidatedSet, …)           — the engine cannot be handed unvalidated items,
                                    because no other path produces a ValidatedSet
```

The aggregate boundary is also where **collect-all error reporting** belongs: unlike a single
value's constructor (where the first violation suffices), a set of definitions authored by a
human deserves every finding in one pass.

## Why It Pairs with Immutability

Validated construction proves validity **at a point in time**. A mutable object can be
invalidated after its constructor ran, so rung 2 on a mutable type quietly degrades back to
rung 4 — consumers can no longer trust the proof, only the current state.

Immutable values close this hole: checked at birth, valid forever. The proof is permanent, so it
is checked once per *value* rather than once per *use* — which also makes the tactic cheap. The
combination — immutable values + construction-time enforcement — is what lets an entire
computational core run with **zero defensive checks** and still be memory- and invariant-safe to
share across threads.

## Relation to FCIS and ROP

The three references describe one architecture from three sides:

- **[FCIS](imperative-shell-functional-core.md)** says the core should be pure computation over
  values. This tactic supplies the contract that makes purity safe: the core's inputs are types
  that *cannot* be invalid, so the core contains no validation, no error paths for malformed
  data, and no dependency on the shell having "remembered to check".
- **[ROP](railway-oriented-programming.md)** says expected failures are values on a failure
  track. Parsing is exactly a railway switch: `parse: WeakType → Result<StrongType, Findings>`.
  The two compose into a boundary rule: **the failure track exists only at construction
  boundaries** — past them, functions take the strong type and need no error track for validity,
  which keeps the core's signatures clean.
- The division of labor: *shape* (rung 1) needs neither runtime checks nor result types;
  *construction* (rungs 2–3) is a railway boundary; *use* needs nothing at all.

## Costs and Limits

- **Type proliferation.** Every guarantee is a type; small wrapper types multiply. The trade is
  usually favorable — each eliminates a class of checks — but gratuitous wrappers with no
  invariant behind them are noise.
- **Not everything is typable.** Invariants involving external state ("this ID exists in the
  database *now*") or expensive global properties can't be carried by a value honestly; enforce
  them at the freshest possible boundary and document the staleness.
- **Serialization re-parses by necessity.** Data arriving from files, wires, or other languages
  is weak-typed at the edge no matter what; the tactic dictates *where* the parse happens (once,
  at the edge), not that it can be skipped.
- **Language leverage varies.** Sum types, non-nullability, and hidden constructors make rungs
  1–2 natural in ML-family languages; in languages without sum types, closed class hierarchies
  and factory-only construction approximate them, and an architecture test can guard what the
  compiler cannot.
- **Construction failure needs good ergonomics.** Fail-fast exceptions suit programmer-error
  invariants (a negative cost is a bug); collected `Result` findings suit human-authored
  aggregates (a content pack with three mistakes deserves three messages). Choosing per boundary
  is part of the design.

## References

- **Minsky, Y.** *Effective ML* (lecture, Harvard CS51, 2010; and Jane Street tech talks).
  [Origin of the slogan "make illegal states unrepresentable"]
- **Minsky, Y., Madhavapeddy, A., & Hickey, J.** *Real World OCaml*. [The tactic applied
  throughout OCaml domain modeling]
- **Wlaschin, S.** "Designing with types" series, *fsharpforfunandprofit.com*; and *Domain
  Modeling Made Functional* (Pragmatic Bookshelf, 2018). [The design method: single-case types,
  choice types, constrained construction]
- **King, A.** "Parse, Don't Validate" (blog post, 2019). [The boundary discipline: return the
  more precise type]
- **Haskell wiki**: "Smart constructors". [The module-boundary enforcement mechanism]
