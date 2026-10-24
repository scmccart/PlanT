# TypeScript Idioms for Immutable-Value Libraries

How the repo's three architecture patterns — [functional core, imperative
shell](imperative-shell-functional-core.md), [railway-oriented
programming](railway-oriented-programming.md), and [make illegal states
unrepresentable](make-illegal-states-unrepresentable.md) — translate into idiomatic TypeScript
for a library whose public surface is pure computation over immutable values. This is a
language-practice reference: it names the TypeScript mechanisms and the community norms around
them, not any particular library's types. Its Rust counterpart is [Rust Idioms for Immutable-Value
Libraries](rust-immutable-value-libraries.md).

## Classes with Private Constructors Are the Nominal Value

TypeScript's type system is structural: any object literal with the right fields satisfies an
interface, which defeats validated construction. A value whose invariant matters (a non-empty
name, a finite number, a ground fact) needs a type nobody can forge:

- **A class with a `private constructor` and static factories** is the nominal value. The
  compiler rejects `new Cost(-1)` outside the class, and a structural look-alike literal is not
  assignable because a class with a private member is compared nominally. This is the closest
  TypeScript gets to a newtype with a private field.
- **Branded types** (`string & { __brand: "X" }`) recover nominality for primitives, but push
  every operation into free functions and offer no place to hang `equals` or `toString()`. Reach
  for a brand only when the value really must stay a bare primitive.
- **Plain interfaces plus free functions** are fine for data with no invariant; they are the
  wrong tool exactly where "illegal states unrepresentable" applies.
- A `private` modifier is erased at runtime, so it is a compile-time guarantee only. Where a
  module-private constructor path must be unreachable even to untyped callers, bind the
  constructor to a module-scoped variable from a `static { }` block and expose only the factory;
  the class itself stays exported for `instanceof` and type positions.
- Do not mirror a C# or Rust layout. A class-per-file habit, `I`-prefixed interfaces, and
  getter/setter pairs are not TypeScript idiom; readonly fields are the accessors.

## `readonly` and `Object.freeze` Together

`readonly` and `ReadonlyArray<T>` are compile-time only: a JavaScript caller, a cast, or an `any`
leak can still mutate. `Object.freeze` is the runtime half, and an immutable-value library uses
both:

- Mark every field `readonly` and every collection `ReadonlyArray`/`ReadonlyMap`/`ReadonlySet`,
  so a TypeScript consumer cannot even write the mutation.
- Freeze the instance as the last line of the constructor (`Object.freeze(this)`) and freeze
  every array the instance holds. `Object.freeze` is shallow: freeze each level you own, and
  remember that elements that are themselves values freeze themselves.
- **Copy arguments on entry** (`Object.freeze([...input])`). Holding the caller's array makes
  the value mutable through an alias the type system cannot see.
- A frozen `Map` is *not* immutable: freezing prevents adding properties, not calling `.set`.
  Treat a `Map` as immutable by never exposing it as anything but `ReadonlyMap` and never
  mutating it after construction; there is no runtime lock to rely on.
- Assert the claim in a test: every public class freezes its instances. A surface test that
  constructs one of each through the public factories and checks `Object.isFrozen` makes the
  claim machine-checked, the TypeScript analog of Rust's `Send + Sync` assertions.
- Freezing is not free on a hot path. Freeze at construction boundaries; do not re-freeze or
  deep-copy values that are already frozen.

## Tagged Unions and `assertNever`

TypeScript has no sum types, but a union of interfaces (or classes) with a literal tag field is
the genuine substitute for a derived-record hierarchy or a Rust enum:

- Put a `readonly kind: "..."` literal on each variant and carry the variant's data on it.
  `{ kind: "preconditionsNotMet"; firstFailingStep: number; missing: ... }` beats an object of
  optional fields whose valid combinations live in prose — the union shape *is* the invariant.
- Consumers `switch` on the tag and end with an exhaustiveness guard:

  ```ts
  function assertNever(value: never): never {
    throw new Error(`Unreachable variant: ${JSON.stringify(value)}`);
  }
  ```

  Adding a variant then breaks every non-exhaustive `switch` at compile time. The throw is
  unreachable for typed callers; it is a programmer-error backstop, not an expected outcome.
- **Decide openness per union**, as in Rust. Domain vocabularies fixed by the design (a term is
  a constant or a variable; a failure kind from a closed contract) stay closed string-literal
  or class unions, and extending them is a deliberate, breaking change. TypeScript has no
  `#[non_exhaustive]`; if a union must be extensible, document it as open and tell consumers to
  keep a `default` arm.
- Prefer a string-literal union over a TypeScript `enum`. Enums emit runtime code, number enums
  admit arbitrary numbers, and a literal union is erased, serializes as itself, and narrows
  just as well.
- Use two-level discrimination when it earns its keep: an outer `kind` (`"success"` /
  `"failure"`) as the union discriminant and an inner vocabulary (`failureKind`) governed by a
  decision record, so a host can switch on either level.

## `Result` vs `undefined` vs `throw`

TypeScript has *three* failure channels, and choosing among them is part of the design — the
counterpart of Rust's `Option`/`Result`/enum split:

- **`undefined`** for routine negative outcomes with nothing to diagnose: "these two things do
  not unify, try the next candidate", "no such schema". It is allocation-free and reads as a
  query. Do not return `null` from the library; one nullish value, `undefined`, avoids the
  `=== null || === undefined` ambiguity.
- **`Result<T, E>`** where the failure carries information the caller acts on: validation
  errors, bound-tripped diagnostics. The native form is a discriminated union:

  ```ts
  type Result<T, E> =
    | { readonly ok: true; readonly value: T }
    | { readonly ok: false; readonly error: E };
  ```

  It narrows on `if (!result.ok)`. A hand-rolled twelve-line type keeps the package
  dependency-free; reaching for a monad library buys combinators a value library rarely needs.
- **A domain union** where "no" is an answer rather than an error (a validity verdict with
  reasons). Not everything negative belongs in `ok: false`.
- **`throw` is for programmer error only**: an internal invariant break, with a message that
  says so ("Planner bug: …"). Never throw for an expected planning outcome, a bound tripped,
  cancellation, or bad-but-constructible input. TypeScript cannot declare `throws`, so a function
  that may throw looks identical to one that cannot: the discipline has to be total.
- **Error values need not extend `Error`.** An error returned as a value is data to inspect, not
  an exception to catch; extending `Error` captures a stack trace nobody asked for. Give error
  classes a `kind` tag, a `message`, and a `toString()`.
- **Cancellation and timeouts are values too**: a pure library polls an injected deadline
  and cancellation flag at a defined checkpoint and returns a distinct failure value. It does not
  throw the signal's reason and does not become `async` for what a clock comparison can do.
- A `Promise` rejection is yet another channel; a pure synchronous library has no reason to
  expose one.

## `bigint` for 64-bit Integers

JavaScript's `number` is an IEEE 754 double: integers above 2^53 silently lose precision, and
`1` and `1.0` are the same value. A library whose data model distinguishes a 64-bit integer from
a double cannot use `number` for both:

- Represent 64-bit integers as `bigint` and doubles as `number`, each in its own tagged
  variant, so a long `1` and a double `1.0` stay distinct *structurally* and never compare equal
  by coercion.
- `bigint` and `number` do not mix in arithmetic or in `===`; that is the point. Convert
  explicitly and only at the boundary.
- `JSON.stringify` throws on a `bigint`. Render it with `.toString()` (as the canonical-key and
  display paths must) and parse it back with `BigInt(text)`.
- Doubles need a validated constructor too: reject `NaN` and the infinities, and normalize
  `-0` to `0`, because `NaN !== NaN` breaks reflexive equality and `Object.is(0, -0)` is false.
  Once that is done, `===` on the stored number is a sound equality.
- Number rendering is part of the contract when a canonical text form matters: JavaScript's
  default `Number.prototype.toString` differs from other runtimes' shortest-round-trip formats at
  exponent boundaries, so render through an explicit function rather than template
  interpolation.
- TypeScript has no unsigned or sized integer types. A bound that Rust rejects by type
  (`u64`, `usize`) becomes validated construction here: a factory that rejects negative,
  fractional, and non-finite inputs, returning a `Result`.

## Canonical Keys Instead of Structural Hashing

JavaScript has no structural equality and no `GetHashCode`: `Map` and `Set` compare object keys
by reference, and `===` on two equal values is false. The idiomatic substitute is a *canonical
key* — a string that is equal exactly when the values are equal:

- Derive each value's key once, in its constructor, and cache it on the instance. Keys are
  computed O(1) per use thereafter.
- The key must be **injective**: two distinct values never share one. Joining parts with a
  separator invites collisions (`"a,b" + "c"` versus `"a" + "b,c"`); `JSON.stringify` of a
  tagged tuple escapes every separator and is the simple, safe encoding. Tag each part with its
  kind so a string `"1"`, a long `1n`, and a double `1` cannot collide.
- Keep the key **private**: out of public signatures and out of enumerable own properties. It is
  an implementation detail for collection membership, not a rendering. `toString()` is the
  human form; do not parse a key back into a value.
- Expose `equals(other)` for the public structural comparison, implemented over the same
  components. Where values of two classes must compare equal in both directions (a value and its
  narrower type-level rewrap), define `equals` to accept both.
- A custom hash combiner over numbers is tempting and almost never worth it: collisions are
  silent and the engine's own string hashing for `Map` keys is faster than hand-rolled mixing in
  JavaScript.
- Behavior stored in a value (a callback, an ordering) has no meaningful equality. Exclude it
  from `equals` and the key, and say so in the doc comment.

## Copy-on-Write Sharing with Frozen `Map`s

An immutable-value library still needs cheap derived versions: a search places thousands of
nearly identical collections side by side. Without a garbage-free persistent structure in the
standard library, the std-only answer mirrors the Rust one:

- **Bucket the collection** into a small outer `Map` of inner `ReadonlyMap`s (by functor,
  index key, or similar). Deriving a new collection copies the outer spine and rebuilds only the
  touched buckets; every untouched bucket is the parent's own instance, shared by reference. Keep
  buckets canonical: delete a bucket when it empties so equality can compare bucket key sets.
- **Never mutate after construction.** The sharing is only sound because no holder writes to a
  shared bucket; the private representation is built, then frozen, then handed out.
- **Cons chains for extend-by-one histories**: a node holding `(entry, parent)` gives O(1)
  extension with perfect sharing and keeps every ancestor valid. Prefer it for accumulating
  bindings, where a persistent map only wins once chains are long enough that lookup dominates.
- Return the same instance when an operation changes nothing (`remove` of an absent element,
  applying an empty substitution). It saves allocation and lets callers use `===` as a fast path.
- Persistent-collection packages (`immutable`, `@rimbu/core`) are the alternative; they are a
  runtime dependency for every consumer, so adopt one only after measuring that copy-on-write is
  too slow. Keep the representation private so the swap stays API-invariant.
- Do not use `structuredClone` or spread-copy a large collection per search step: it is O(n) per
  node and erases the sharing.
- Interior mutability has no place on value types. The accepted exception is a module-level
  counter that mints globally fresh identities: process-global identity generation, not shared
  mutable state.

## `AbortSignal` for Cooperative Cancellation

The platform's cancellation primitive is `AbortSignal`, and it exists in every modern JavaScript
runtime, so a library does not need to invent a token class:

- The caller creates an `AbortController`, passes `controller.signal` in, and aborts when it
  wishes. The library **polls `signal.aborted`** at a defined checkpoint. It does not attach
  event listeners (a listener on a long-lived signal leaks) and does not throw `signal.reason`.
  A distinct failure value reports that the call stopped early.
- **Type the option by what is read, not by the platform class.** `AbortSignal` is declared by
  the DOM and Node type libraries; a package compiled with neither (for instance a build config with
  `types: []` that pulls in no ambient libs) cannot name it. Declare a structural interface
  `{ readonly aborted: boolean }` — every `AbortSignal` satisfies it — and accept that.
- The same reasoning applies to other platform globals a pure core touches, such as
  `performance.now`: inject a clock function (`() => number`) with the platform default, so tests
  drive deadlines without sleeping and the core stays free of ambient state.
- Cancellation is checked at the search's own checkpoints, so it is cooperative and not
  preemptive; a synchronous loop cannot be interrupted any other way.

## Packaging a Zero-Dependency Library for npm

- **Runtime dependencies are a budget, spent reluctantly.** Dev-only imports (property testing)
  are `devDependencies` and must never be reachable from `src/`. A published manifest with a
  `dependencies` entry is a regression: assert its absence in a manifest test, not a build script.
- **Relative `.ts` specifiers only inside the source tree.** Node runs `.ts` files directly, so
  imports name the real file; keep every import relative. `allowImportingTsExtensions` lets the
  source type-check, and `rewriteRelativeImportExtensions` makes `tsc` emit `.js` specifiers in
  `dist/`. Set `erasableSyntaxOnly` so the source uses no enums, namespaces, or parameter
  properties and stays runnable by Node's type stripping.
- **Compile with `tsc` alone.** ESM only, with a separate build config (`tsconfig.build.json`)
  that sets `types: []` so nothing in `src/` can reach a Node or DOM global the consumer may lack.
  The package's `package.json` is the published manifest, so its `version` is the single
  declaration. A CommonJS build doubles the surface for no consumer the repository targets.
- **Declare the entry point through an `exports` map**, which means a TypeScript consumer needs
  `moduleResolution` of `node16`, `nodenext`, or `bundler`; the legacy `node` resolution cannot
  read the map and will not find the types. Verify the exact consumer configuration in CI by
  installing the packed tarball into a bare project and type-checking a snippet — the quick start
  itself is the best snippet.
- **Barrel files re-export, nothing more.** Export types with `export type { … }` so they erase;
  re-export a layer as a namespace (`export * as layer from "./layer/mod.ts"`) when a flat
  surface would collide.
- **Machine-check the layering.** A test that scans each layer's import specifiers and fails when
  a lower layer imports a higher one turns the dependency rule from convention into a build
  failure; Rust gets this from crate boundaries, TypeScript needs a test or a lint rule.
- **Document every export.** TypeDoc with `requiredToBeDocumented` and warnings as errors fails on
  a public symbol without a doc comment, the analog of Rust's `missing_docs`. Quick-start code in a README should be run, not just read.
- **Pin the toolchain** (the Node version in `.nvmrc`, and exact devDependency versions) in CI and in the README, so formatting and lint
  results do not drift between machines.

## Testing Idioms

- **Property tests** (`fast-check`) express the algebraic laws a value library claims —
  round-trips, idempotence, commutativity up to renaming — with arbitraries as first-class
  values, so one type can have sparse and adversarial generators.
- **Data-driven corpora**: enumerate the data files at runtime and register one named
  `test` per case, so `--test-name-pattern` works and a failure names its case. Fail loudly
  on a malformed or unreadable file rather than skipping it. Read the files with a strict,
  minimal JSON reader when the standard parser would silently lose information (for example
  integers beyond 2^53 or duplicate keys).
- **Assert the surface**: a test that lists the expected runtime exports of each public module
  and checks `Object.keys` equality catches an accidental export or a forgotten re-export; types
  have no runtime presence, so the compiler covers those.
- **Test the no-throw property** where the contract promises it: fuzz the public entry points and
  assert that every outcome is a value, never an exception.
