# Railway Oriented Programming (ROP)

**Document Type**: General Reference (Theory)
**Last Updated**: 2026-07-04

## Purpose

This document provides **general Railway Oriented Programming theory and concepts**, independent of any specific language or library. It explains what ROP is, the two-track model behind it, the adapter functions that make composition work, and when to use (and not use) the pattern. Theory snippets use F# (the pattern's native notation); a dedicated section shows the full encoding in modern C# (C# 14 / .NET 10).

Together with the companion [Imperative Shell, Functional Core](imperative-shell-functional-core.md) reference, it forms the code-architecture half of Planter's implementation-agnostic reference baseline; the planning-theory half is covered by [GOAP](goap.md), [STRIPS](strips.md), and [Unification](unification.md). Planter's own architecture decisions are recorded separately in [docs/adr/](../adr/).

---

## Table of Contents

- [Introduction](#introduction)
- [What is Railway Oriented Programming?](#what-is-railway-oriented-programming)
- [History and Origins](#history-and-origins)
- [Core Concepts](#core-concepts)
  - [The Result Type](#the-result-type)
  - [Switches and Tracks](#switches-and-tracks)
  - [Composition Problem](#composition-problem)
- [The Adapter Toolkit](#the-adapter-toolkit)
  - [Bind](#bind)
  - [Map](#map)
  - [Tee](#tee)
  - [TryCatch](#trycatch)
  - [Double-Map and Recovery](#double-map-and-recovery)
- [Designing the Error Type](#designing-the-error-type)
- [ROP in C#](#rop-in-c)
  - [Result as a Closed Record Hierarchy](#result-as-a-closed-record-hierarchy)
  - [Adapters as Extension Members](#adapters-as-extension-members)
  - [Error Unions as Derived Records](#error-unions-as-derived-records)
  - [The Pipeline and the Edge](#the-pipeline-and-the-edge)
  - [Encoding Notes](#encoding-notes)
- [Errors vs. Panics](#errors-vs-panics)
- [Relationship to Other Concepts](#relationship-to-other-concepts)
- [When to Use ROP](#when-to-use-rop)
- [Advantages and Disadvantages](#advantages-and-disadvantages)
- [Practical Considerations](#practical-considerations)
- [References](#references)

## Introduction

Most business workflows are described as a straight-line sequence of steps: validate the request, look up the record, apply the change, persist it, notify someone. But every one of those steps can also fail — and error handling code tends to bury the happy path under nested conditionals, early returns, and try/catch blocks scattered across the flow.

Railway Oriented Programming is a way to keep the happy path readable while treating errors as first-class citizens. Instead of hiding failures in exceptions or `null` returns, every step's signature says explicitly that it can fail, and a small toolkit of composition functions snaps the steps together so that failures automatically bypass the rest of the pipeline.

## What is Railway Oriented Programming?

ROP models a workflow as a **two-track railway**:

- The **success track** carries the value produced so far.
- The **failure track** carries an error describing what went wrong.

Each step in the workflow is a **switch**: it accepts input on the success track and routes its output onto either track. Once a value is on the failure track, it travels straight to the end of the railway — subsequent steps are skipped without any explicit conditional logic at the call sites.

```mermaid
flowchart LR
    In([Request]) --> V[Validate]
    V -->|ok| U[UpdateRecord]
    V -->|error| F1[/failure track/]
    U -->|ok| S[Save]
    U -->|error| F1
    S -->|ok| Out([Success result])
    S -->|error| F1
    F1 --> Err([Failure result])

    style Out stroke:#28a745,stroke-width:2px
    style Err stroke:#dc3545,stroke-width:2px
```

The pipeline reads exactly like the happy-path description — `validate → update → save` — yet handles every failure case. The error-handling logic lives in the **composition mechanism**, not in the steps themselves.

## History and Origins

The name and the railway metaphor come from **Scott Wlaschin**, who introduced the pattern in a 2014 talk and article series on *F# for Fun and Profit* as a beginner-friendly way to explain monadic error handling to programmers without a functional programming background.

The underlying machinery is much older:

- The **`Either` monad** in Haskell (and ML-family sum types generally) has modeled "a value or an error" since the 1990s.
- **Kleisli composition** — composing functions of the form `a → m b` — is the category-theoretic backbone; ROP's `bind` is exactly the `Either`/`Result` monad's bind.
- Languages designed after this era bake the idea in: **Rust's `Result<T, E>`** with the `?` operator, **Swift's `Result`**, **Kotlin's `runCatching`**, and F#'s own `Result` type (added to the standard library in F# 4.1, partly due to the popularity of Wlaschin's articles).

Wlaschin's contribution was pedagogical: the two-track diagram gives teams a shared visual vocabulary for a pattern that otherwise requires comfort with monads to discuss.

## Core Concepts

### The Result Type

The foundation is a **sum type** (discriminated union) with exactly two cases:

```fsharp
type Result<'Success, 'Failure> =
    | Ok of 'Success
    | Error of 'Failure
```

A function that can fail returns a `Result` instead of throwing or returning `null`:

```plaintext
validateName : Request → Result<Request, ValidationError>
```

The failure possibility is now part of the **type signature**. A caller cannot forget to handle it — the compiler (in languages with exhaustive matching) forces both cases to be addressed, unlike exceptions, which are invisible in signatures, or `null`, which is silently ignorable.

### Switches and Tracks

ROP's vocabulary classifies functions by their shape:

| Shape | Signature | Railway picture |
|---|---|---|
| **One-track function** | `a → b` | A straight segment; cannot fail |
| **Switch** | `a → Result<b, e>` | One input, two outputs (points/turnout) |
| **Two-track function** | `Result<a, e> → Result<b, e>` | Parallel tracks; composable end-to-end |
| **Dead-end function** | `a → unit` | A side effect with no output (logging, notification) |

Only **two-track functions compose directly** — the output shape of one matches the input shape of the next. The core move of ROP is converting the other shapes into two-track form using adapters.

### Composition Problem

Switches do not compose with each other as-is: `validate` returns `Result<Request, Error>`, but `update` expects a plain `Request`, not a `Result`.

```plaintext
validate : Request → Result<Request, Error>
update   : Request → Result<Request, Error>

validate >> update   // ✗ type mismatch: Result ≠ Request
```

This is where the adapter toolkit comes in.

## The Adapter Toolkit

ROP is, in practice, a small set of higher-order functions that lift ordinary functions into two-track form. Names vary by library (`bind`/`flatMap`/`andThen`, `map`/`select`, `tee`/`tap`), but the shapes are universal.

### Bind

**`bind`** converts a switch into a two-track function. If the input is on the success track, run the switch; if it is already on the failure track, pass the failure through untouched.

```fsharp
let bind switchFn twoTrackInput =
    match twoTrackInput with
    | Ok success -> switchFn success
    | Error failure -> Error failure
```

With `bind`, the whole pipeline composes:

```fsharp
let workflow request =
    validate request
    |> bind canonicalize
    |> bind updateRecord
    |> bind save
```

`bind` is the reason failures "bypass" later steps: each bound step begins by checking which track the value is on, and a failure short-circuits every remaining stage. This is exactly the monadic bind of the `Result`/`Either` monad — Rust's `?` operator and Haskell's `do` notation are syntactic forms of the same operation.

### Map

**`map`** lifts a one-track function (one that cannot fail) onto the success track:

```fsharp
let map oneTrackFn twoTrackInput =
    match twoTrackInput with
    | Ok success -> Ok (oneTrackFn success)
    | Error failure -> Error failure
```

Use `map` for pure transformations — formatting, projection, unit conversion — that should participate in the pipeline but have no failure mode of their own.

### Tee

**`tee`** (after the plumbing fitting) turns a dead-end side effect into a pass-through, so effects like logging can sit inside the pipeline without breaking the flow:

```fsharp
let tee deadEndFn x =
    deadEndFn x
    x

// usage:  |> map (tee log)
```

Note that `tee`d functions run **for their effects** — if the effect itself can fail (e.g., a database write), it should be a switch wrapped with [`tryCatch`](#trycatch) instead, so its failure is captured on the failure track.

### TryCatch

Real systems call code that throws. **`tryCatch`** converts an exception-throwing function into a switch at the boundary:

```fsharp
let tryCatch fn exnHandler x =
    try
        Ok (fn x)
    with
    | ex -> Error (exnHandler ex)
```

This confines exceptions to the edges of the pipeline; inside it, all failures travel as data.

### Double-Map and Recovery

Two adapters operate on the **failure track**:

- **`mapError`** (double-map's failure half) transforms the error value — e.g., converting internal error types into user-facing messages at the end of the pipeline.
- **`orElse` / recovery** functions can move a value **back to the success track** — e.g., substituting a default when a lookup fails. This is the only adapter that rejoins the tracks, and it should be used deliberately: silent recovery is how failures get lost.

## Designing the Error Type

The failure track needs a payload, and its design determines how useful the pattern is. The recommended approach is a **discriminated union per workflow**, enumerating every way the workflow can fail:

```fsharp
type PlaceOrderError =
    | ValidationError of FieldName * Message
    | ProductNotFound of ProductCode
    | PricingError of Message
    | RemoteServiceError of ServiceName * Exception
```

Guidelines:

1. **One error type per workflow**, not one global error type. A global union grows unboundedly and couples unrelated workflows; per-workflow unions stay small and exhaustively matchable.
2. **Errors are domain concepts.** "Product not found" is part of the ubiquitous language and deserves a name, the same as any entity or event.
3. **Strings are for humans, cases are for code.** Match on the union case to decide behavior; render strings only at the outermost edge.
4. **Widen with `mapError`.** When composing sub-workflows with different error types, map each into the caller's error union rather than forcing a shared type downward.

## ROP in C#

The pattern ports cleanly to modern C# (C# 14 / .NET 10). C# has no discriminated unions yet, but a **closed record hierarchy** — an abstract record with a private constructor and nested derived records as the cases — is a good-enough substitute: cases are one-line positional records, pattern matching deconstructs them, and no code outside the hierarchy can add a case.

### Result as a Closed Record Hierarchy

```csharp
public abstract record Result<TSuccess, TFailure>
{
    private Result() { }   // closed: only the nested cases can derive

    public sealed record Ok(TSuccess Value) : Result<TSuccess, TFailure>;
    public sealed record Error(TFailure Failure) : Result<TSuccess, TFailure>;
}
```

The private constructor is the closure trick: nested types can access the containing type's private members, so `Ok` and `Error` compile, but nothing else can derive from `Result`. A `using` alias keeps the nested-case names readable at call sites:

```csharp
using OrderResult = Result<PricedOrder, PlaceOrderError>;
```

What this substitute does **not** give you is compiler-checked exhaustiveness: the compiler cannot prove the hierarchy is closed, so every `switch` expression needs a discard arm. The convention is `_ => throw new UnreachableException()` — an impossible case fails loudly instead of silently returning a default.

### Adapters as Extension Members

C# 14 extension members let the adapters attach directly to `Result` values without the classic `static Helper(this ...)` boilerplate, and let type parameters sit on the `extension` block where they are shared:

```csharp
public static class ResultExtensions
{
    extension<TIn, TError>(Result<TIn, TError> result)
    {
        public Result<TOut, TError> Bind<TOut>(Func<TIn, Result<TOut, TError>> next) =>
            result switch
            {
                Result<TIn, TError>.Ok(var value)    => next(value),
                Result<TIn, TError>.Error(var error) => new Result<TOut, TError>.Error(error),
                _ => throw new UnreachableException(),
            };

        public Result<TOut, TError> Map<TOut>(Func<TIn, TOut> transform) =>
            result.Bind(value => new Result<TOut, TError>.Ok(transform(value)));

        public Result<TIn, TError> Tee(Action<TIn> effect) =>
            result.Map(value => { effect(value); return value; });

        public Result<TIn, TOut> MapError<TOut>(Func<TError, TOut> transform) =>
            result switch
            {
                Result<TIn, TError>.Ok(var value)    => new Result<TIn, TOut>.Ok(value),
                Result<TIn, TError>.Error(var error) => new Result<TIn, TOut>.Error(transform(error)),
                _ => throw new UnreachableException(),
            };
    }
}
```

`tryCatch` follows the same shape as a static factory (`try { return Ok } catch { return Error }`); recovery (`OrElse`) is a `switch` that maps the `Error` case back to an `Ok`.

### Error Unions as Derived Records

The per-workflow error union from [Designing the Error Type](#designing-the-error-type) uses the same closed-hierarchy encoding:

```csharp
public abstract record PlaceOrderError
{
    private PlaceOrderError() { }

    public sealed record Validation(string Field, string Message)        : PlaceOrderError;
    public sealed record ProductNotFound(string ProductCode)             : PlaceOrderError;
    public sealed record Pricing(string Message)                         : PlaceOrderError;
    public sealed record RemoteService(string Service, Exception Cause)  : PlaceOrderError;
}
```

Records earn their keep here: value equality makes error cases directly assertable in tests, and `ToString()` gives readable diagnostics for free.

### The Pipeline and the Edge

With the adapters in place, the workflow reads as the straight-line happy path, exactly as in the F# original:

```csharp
public static OrderResult PlaceOrder(OrderRequest request) =>
    Validate(request)                 // OrderRequest → Result<ValidOrder, PlaceOrderError>
        .Bind(CheckProducts)          // ValidOrder   → Result<CheckedOrder, PlaceOrderError>
        .Bind(Price)                  // CheckedOrder → Result<PricedOrder, PlaceOrderError>
        .Tee(order => logger.LogInformation("Priced order {Id}", order.Id));
```

At the outermost edge, one `switch` expression unpacks both tracks — nested positional patterns reach through `Error` into the specific error case:

```csharp
IResult response = PlaceOrder(request) switch
{
    OrderResult.Ok(var order) => Results.Ok(order),

    OrderResult.Error(PlaceOrderError.Validation(var field, var message))
        => Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] }),
    OrderResult.Error(PlaceOrderError.ProductNotFound(var code))
        => Results.NotFound(code),
    OrderResult.Error(var error)
        => Results.Problem(error.ToString()),

    _ => throw new UnreachableException(),
};
```

### Encoding Notes

- **Exhaustiveness is by convention, not compiler.** Adding a case to an error union does not produce warnings at match sites the way an F# union does; the `UnreachableException` arm plus test coverage stand in for that check.
- **Allocation**: records are reference types, so every step allocates a wrapper. `record struct` cannot participate in inheritance, so the two-case hierarchy cannot be made allocation-free directly — for genuinely hot paths, a `readonly record struct` with an `IsOk` flag and both fields trades pattern-matching elegance for zero allocation.
- **Nullable reference types complement, not replace.** `<Nullable>enable</Nullable>` eliminates *accidental* nulls; `Result` models *deliberate* failure. Use both.
- **Watch the language.** Native discriminated unions are an active C# language proposal; when they land, this encoding is designed to be mechanically replaceable.

## Errors vs. Panics

ROP is for **expected, recoverable, domain-relevant failures** — the ones a domain expert would recognize as part of the workflow ("the order can be rejected if the product code is unknown"). It is *not* a replacement for every exception. Wlaschin himself distinguishes three categories:

| Category | Example | Handling |
|---|---|---|
| **Domain errors** | Invalid input, business rule violation, not found | `Result` — model on the failure track |
| **Panics** | Out of memory, index out of range, broken invariant | Let it crash / top-level handler; a `Result` cannot fix a corrupted program state |
| **Infrastructure errors** | Network timeout, database unavailable | Judgment call: `Result` if the workflow can respond (retry, fallback), exception if not |

Routing panics through `Result` is a known anti-pattern: it forces every caller to handle conditions no caller can meaningfully respond to, and it can silently carry a corrupted state forward.

## Relationship to Other Concepts

- **`Either`/`Result` monad**: ROP *is* this monad, presented visually. `bind` = monadic bind, `map` = functor map.
- **Applicative validation**: `bind` short-circuits at the first failure. For *validation*, it is usually better to collect **all** errors at once (applicative style, combining a list of errors) and only then enter the railway. Many libraries offer a `Validation` type for this; ROP proper takes over after validation.
- **[Imperative Shell, Functional Core](imperative-shell-functional-core.md)**: complementary. FCIS says *where* pure logic lives (the core) and where effects live (the shell); ROP says *how* the steps inside a workflow compose and how their failures flow. A common combination is a functional core whose public workflow functions return `Result`, with the shell matching on the outcome to perform I/O.
- **Language analogues**: Rust `Result` + `?`; Haskell `Either` + `do`; Go's `if err != nil` convention is the same discipline without the composition operators (every call site writes `bind` by hand).

## When to Use ROP

### Good Use Cases

✅ **Multi-step business workflows** where several steps can each fail (validation → transformation → persistence pipelines)
✅ **Domain errors that callers must handle** — making failure visible in signatures prevents forgotten cases
✅ **Parsing and validation boundaries** where untrusted input enters the system
✅ **Composing sub-workflows** whose failures need to aggregate into a caller's error model
✅ **Languages with sum types and exhaustive matching** (F#, Rust, Swift, Kotlin, TypeScript unions; C# via closed record hierarchies — see [ROP in C#](#rop-in-c) — or library support)

### Poor Use Cases

❌ **Unrecoverable failures** (panics, invariant violations) — crash or escalate instead
❌ **Single-step operations** with one failure mode — a plain conditional is clearer
❌ **Hot inner loops** in performance-critical code where allocation of result wrappers matters
❌ **Codebases/teams committed to exceptions** — a half-converted codebase with both idioms is worse than either alone
❌ **Deeply effectful orchestration** (parallel calls, compensation/sagas) — the linear railway picture stops fitting; reach for more specialized tools

## Advantages and Disadvantages

### Advantages

✅ **Honest signatures**: failure is visible in the type; the compiler enforces handling
✅ **Readable happy path**: the pipeline reads as the straight-line workflow description
✅ **Centralized error flow**: bypass logic lives in `bind`, written once, not per call site
✅ **Composability**: workflows snap together from smaller workflows with the same shape
✅ **Testability**: each switch is a pure function returning data — assert on `Ok`/`Error` directly, no exception-catching test scaffolding
✅ **Total error enumeration**: a per-workflow error union documents every failure mode in one place

### Disadvantages

❌ **Ceremony without language support**: in languages lacking sum types/pattern matching, the encoding is verbose and easy to misuse
❌ **Learning curve**: `bind`/`map`/`tee` are unfamiliar vocabulary for teams new to functional style
❌ **Short-circuit-only by default**: collecting multiple errors requires stepping outside plain ROP (applicative validation)
❌ **Interop friction**: exception-based libraries force `tryCatch` wrappers at every boundary
❌ **Stack traces**: an `Error` value carries only what you put in it; unlike an exception it has no automatic trace, so diagnostic context must be added deliberately
❌ **Overuse risk**: applied to panics or trivial code, it adds indirection without benefit

## Practical Considerations

1. **Start at the boundaries.** Introduce `Result` at input validation and external-call edges first; let it spread inward only where it pays for itself.
2. **Keep the pipeline linear.** If a workflow needs branching, extract the branch into its own switch function so the top-level railway stays readable.
3. **Name the adapters consistently.** Pick one vocabulary (`bind`/`map`/`mapError`/`tee`) and use it everywhere; mixed naming across a codebase destroys the pattern's readability benefit.
4. **Convert errors late.** Carry structured error values through the pipeline; render messages/status codes only at the outermost shell.
5. **Don't lose failures.** Recovery combinators (`orElse`, defaulting) rejoin the tracks — every use should be a conscious domain decision, ideally logged.
6. **Prefer language-native forms.** Rust's `?`, F# computation expressions (`result { ... }`), and Haskell `do` express the same pipeline with less noise than explicit `bind` chains.

## References

### Primary Sources

- **Scott Wlaschin** (2014). "Railway Oriented Programming." *F# for Fun and Profit*. fsharpforfunandprofit.com/rop — the canonical article, talk, and slide deck introducing the metaphor.
- **Scott Wlaschin** (2018). *Domain Modeling Made Functional*. Pragmatic Bookshelf. Chapters 9–10 apply ROP to a full order-placing workflow, including error type design.
- **Scott Wlaschin** (2019). "Against Railway-Oriented Programming." *F# for Fun and Profit*. The author's own list of misuses — panics through `Result`, ROP where exceptions are fine, ROP without team buy-in.

### Background

- **Philip Wadler** (1995). "Monads for functional programming." — the theoretical basis for `bind`-style composition.
- **Rust `std::result` documentation** — a mainstream, pragmatic realization of the same pattern with `?` sugar.

### Library Realizations

- **F#**: built-in `Result` module; `FsToolkit.ErrorHandling` for computation expressions
- **C#**: hand-rolled closed record hierarchy (see [ROP in C#](#rop-in-c)); `CSharpFunctionalExtensions` (Vladimir Khorikov), `LanguageExt`
- **TypeScript**: `neverthrow`, `fp-ts` / `effect`
- **Kotlin**: `Arrow` (`Either`, `Raise`)
