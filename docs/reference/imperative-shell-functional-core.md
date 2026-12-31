# Imperative Shell, Functional Core (FCIS)

**Document Type**: General Reference (Theory)
**Last Updated**: 2026-07-04

## Purpose

This document provides **general Functional Core / Imperative Shell theory and concepts**, independent of any specific language or framework. It explains what the pattern is, how the core/shell split works, why values make good boundaries, and the testing model that falls out of the architecture.

Together with the companion [Railway Oriented Programming](railway-oriented-programming.md) reference, it forms the code-architecture half of Planter's implementation-agnostic reference baseline; the planning-theory half is covered by [GOAP](goap.md), [STRIPS](strips.md), and [Unification](unification.md). Planter's own architecture decisions are recorded separately in [docs/adr/](../adr/).

---

## Table of Contents

- [Introduction](#introduction)
- [What is Functional Core, Imperative Shell?](#what-is-functional-core-imperative-shell)
- [History and Origins](#history-and-origins)
- [Core Concepts](#core-concepts)
  - [The Functional Core](#the-functional-core)
  - [The Imperative Shell](#the-imperative-shell)
  - [Values as Boundaries](#values-as-boundaries)
  - [Decisions vs. Dependencies](#decisions-vs-dependencies)
- [The Sandwich Pattern](#the-sandwich-pattern)
- [Testing Model](#testing-model)
- [Structuring the Core's Outputs](#structuring-the-cores-outputs)
- [Relationship to Other Architectures](#relationship-to-other-architectures)
- [When to Use FCIS](#when-to-use-fcis)
- [Advantages and Disadvantages](#advantages-and-disadvantages)
- [Practical Considerations](#practical-considerations)
- [References](#references)

## Introduction

Most code intertwines two very different kinds of work: **deciding** what should happen (parsing, validating, computing, choosing) and **doing** it (reading files, calling services, writing databases, printing output). When the two are mixed, every test needs mocks, every function is hard to reason about, and every change risks unrelated side effects.

Functional Core, Imperative Shell is an architectural pattern that separates them structurally: all decision-making lives in **pure functions** operating on immutable values (the core), and all interaction with the outside world lives in a thin **imperative layer** around it (the shell). The result is a system where the bulk of the logic can be tested and reasoned about without any test doubles, and the effectful code is too simple to hide many bugs.

## What is Functional Core, Imperative Shell?

The pattern divides a program into two zones with a strict dependency direction:

```mermaid
flowchart TB
    subgraph Shell["Imperative Shell"]
        direction TB
        IO1[Read inputs<br/>files · network · DB · clock]
        IO2[Apply effects<br/>writes · sends · renders]
    end
    subgraph Core["Functional Core"]
        Pure["Pure functions on immutable values<br/>parse · validate · compute · decide"]
    end

    IO1 -->|values in| Pure
    Pure -->|values out| IO2

    style Core stroke:#28a745,stroke-width:3px
    style Shell stroke:#0077cc,stroke-width:2px
```

- The **core** never performs I/O, never reads the clock, never mutates shared state. Given the same inputs, it always returns the same outputs.
- The **shell** performs all effects but makes as few decisions as possible. Its job is to gather inputs, hand them to the core, and enact whatever the core returns.
- **The shell depends on the core; the core knows nothing about the shell.** No interfaces for repositories or gateways cross into the core — only plain values do.

The design goal is often summarized as: **maximize the code that is easy to reason about, minimize the code that isn't, and keep the boundary between them sharp.**

## History and Origins

The name comes from **Gary Bernhardt**, whose 2012 screencast *"Functional Core, Imperative Shell"* (Destroy All Software) and widely cited conference talk **"Boundaries"** (SCNA 2012 / RailsConf 2013) articulated the pattern and — crucially — the idea of using *values* rather than *interfaces* as the boundary between components.

The ingredients are older:

- **Purely functional programming** (Haskell tradition): push effects to the program edge; the type system enforces it via `IO`.
- **Hexagonal Architecture / Ports and Adapters** (Alistair Cockburn, 2005) and **Onion/Clean Architecture**: domain at the center, infrastructure at the edge — FCIS shares the layering instinct but replaces "domain depends on port interfaces" with "domain is pure functions over values."
- **"Mock-free" testing critiques**: Bernhardt's talk frames FCIS explicitly as the alternative to isolated unit tests built on mocks, which he argued verify the test's assumptions rather than the system's behavior.

**Mark Seemann** later sharpened the operational form of the pattern as the **"impureim sandwich"** (impure–pure–impure, 2020), and the Boundaries talk's "values as messages" idea directly prefigures architectures like Elm and Redux, where pure functions return descriptions of effects for a runtime shell to execute.

## Core Concepts

### The Functional Core

The core contains the program's **policy**: everything that can be expressed as a computation from inputs to outputs.

Characteristics:

- **Pure**: no observable side effects; output depends only on arguments. The clock, random seeds, and configuration are *arguments*, not ambient reads.
- **Immutable data**: the core consumes and produces values; it never mutates its inputs.
- **Heavy on paths, light on dependencies**: this is where the branching lives — validation rules, state transitions, calculations, conflict resolution. Complex logic is cheap here because every path is directly testable.
- **Total where possible**: expected failures are returned as data (see [Railway Oriented Programming](railway-oriented-programming.md)) rather than thrown.

### The Imperative Shell

The shell contains the program's **mechanism**: everything that touches the world.

Characteristics:

- **Effectful**: file systems, sockets, databases, UI, clocks, randomness, environment.
- **Heavy on dependencies, light on paths**: ideally the shell has few or no conditionals — it sequences calls. Bernhardt's heuristic: if you feel the need to unit test the shell, it has too many decisions in it; move them into the core.
- **Thin**: a shell function reads like a recipe — *fetch this, call the core, write that* — with the interesting logic elsewhere.
- **The outermost layer**: the process entry point, request handler, or event loop is shell code by definition.

### Values as Boundaries

The interface between shell and core is **plain data**, not abstractions:

- The shell does not pass the core a `Database` or `IEmailGateway`; it passes the *rows already read* and receives back the *email already composed*.
- Values are inert, serializable, comparable, and printable — which makes the boundary observable, loggable, and trivially fakeable in tests (a fake value is just... a value).
- Because values don't encode *where they came from*, the core is automatically decoupled from infrastructure without any inversion-of-control machinery.

This is the pattern's sharpest departure from ports-and-adapters: **dependency inversion via data instead of via interfaces**.

### Decisions vs. Dependencies

A useful lens from the Boundaries talk for classifying any piece of code:

| | Few decisions | Many decisions |
|---|---|---|
| **Few dependencies** | Trivial glue — fine anywhere | **Functional core** — pure, path-rich logic |
| **Many dependencies** | **Imperative shell** — effectful sequencing | ⚠️ The danger zone: refactor by extracting the decisions into the core |

Code with both many dependencies *and* many decisions is the source of most testing pain; FCIS is fundamentally a discipline for never letting that quadrant accumulate.

## The Sandwich Pattern

The canonical shape of a shell operation is the **impureim sandwich** (Seemann): impure → pure → impure.

```plaintext
handlePlaceOrder(request):                      // SHELL
    customer  = db.loadCustomer(request.id)     // impure: gather
    inventory = db.loadInventory(request.items) // impure: gather
    now       = clock.utcNow()                  // impure: gather

    decision  = placeOrder(request, customer,   // PURE: decide
                           inventory, now)      //   (the whole domain lives here)

    match decision:                             // impure: enact
      | Accepted(order, events) →
          db.save(order); bus.publish(events)
      | Rejected(reason) →
          respond(422, reason)
```

Everything above and below the pure call is deliberately boring. If the pure step needs data you can't know whether to fetch until mid-computation, either fetch it pessimistically up front, or split the workflow into two sandwiches — resisting the temptation to hand the core a callback into the database, which would dissolve the boundary.

```mermaid
sequenceDiagram
    participant W as World (DB, clock, bus)
    participant S as Shell
    participant C as Core (pure)

    S->>W: read inputs
    W-->>S: values
    S->>C: call with values
    Note over C: all decisions happen here
    C-->>S: decision value
    S->>W: apply effects
```

## Testing Model

FCIS yields a distinctive, mock-free test distribution:

1. **Core → many fast unit tests, zero test doubles.** Construct input values, call the function, assert on the returned value. Every branch in the domain logic is reachable this way. Property-based testing fits naturally, since pure functions over values are exactly what property frameworks generate against.
2. **Shell → few integration tests.** Because the shell has (ideally) no branching, a handful of end-to-end or integration tests covering "the wiring works" suffices. There is little logic to get wrong, so there is little to test.
3. **No mocked unit tests for the middle.** The classic mockist layer — services tested by verifying calls on stubbed collaborators — largely disappears, because the collaboration happens through inspectable values instead of through interfaces.

This inverts the traditional test pyramid's problem area: instead of slow, brittle tests around effectful logic, the effects are quarantined where a small number of tests cover them.

## Structuring the Core's Outputs

The core cannot perform effects, so when a decision *implies* effects, it must **return a description of them** as data. Common forms, in increasing generality:

- **Result values**: the decision itself (`Accepted(order)` / `Rejected(reason)`), with the shell mapping each case to effects — see [Railway Oriented Programming](railway-oriented-programming.md) for composing these inside the core.
- **Domain events**: a list of facts (`OrderPlaced`, `StockReserved`) the shell publishes/persists.
- **Command/effect lists**: explicit instructions (`SendEmail(to, body)`, `Schedule(retryAt)`) the shell interprets. This is the Elm architecture's `Cmd`, and at full generality becomes an interpreter over an effect description (free monads and friends) — powerful but a significant complexity step up; most systems stop at results plus events.

The rule of thumb: the core says *what should happen*; the shell decides *nothing* except how to make it happen.

## Relationship to Other Architectures

- **Hexagonal / Ports and Adapters, Onion, Clean Architecture**: same intent (isolate the domain from infrastructure), different mechanism. Those architectures let the domain call outward through interfaces the infrastructure implements; FCIS forbids the domain from calling outward at all — the shell pre-fetches inputs and post-applies outputs. FCIS cores are consequently simpler but demand that required data be knowable up front (or the workflow be split).
- **[Railway Oriented Programming](railway-oriented-programming.md)**: complementary, and commonly combined. FCIS locates the pure/impure boundary; ROP structures the pure workflow inside the core and makes its failure modes explicit data for the shell to act on.
- **Elm Architecture / Redux**: industrial-scale FCIS — a pure `update : Msg → Model → (Model, Cmd)` core with a runtime shell executing the commands.
- **Event sourcing**: pairs naturally; a pure `decide : State → Command → Event list` function is a functional core, and the store/dispatcher is the shell.
- **Haskell-style purity**: FCIS is the disciplined-by-convention version of what `IO`-typed languages enforce by construction.

## When to Use FCIS

### Good Use Cases

✅ **Logic-heavy domains** — planners, pricing engines, rule evaluation, compilers, game simulation — where the decision code dwarfs the I/O code
✅ **Code that must be exhaustively tested** without slow or flaky infrastructure in the loop
✅ **Deterministic replay/debugging needs** — a pure core can re-run any recorded input exactly
✅ **Cross-platform or multi-host logic** — a pure core ports cleanly (server, CLI, WASM) because it has no environmental hooks
✅ **Property-based and conformance testing** — pure value-in/value-out functions are the ideal target

### Poor Use Cases

❌ **I/O-dominated glue services** (proxying, ETL piping) with little decision logic — there is no core worth extracting
❌ **Workflows whose data needs are inherently interactive** — when each step's required reads depend on the last step's computation, the sandwich degenerates into many thin layers; consider ports-and-adapters or effect interpreters instead
❌ **Very large working sets** — "load everything, then decide" can be infeasible when inputs won't fit in memory; the shell must page/stream, which pushes decisions back into it
❌ **Hot paths where copying immutable values is prohibitive** (though persistent data structures often mitigate this)

## Advantages and Disadvantages

### Advantages

✅ **Mock-free testing** of all business logic; tests assert on values, not interactions
✅ **Local reasoning**: a pure function's behavior is fully determined by its arguments
✅ **Sharp blame boundaries**: a wrong decision is a core bug; a failed effect is a shell bug
✅ **Refactoring safety**: the core can be restructured freely behind its value interface
✅ **Concurrency-friendly**: immutable values and pure functions are trivially safe to parallelize
✅ **Observable boundary**: every core input/output can be logged, recorded, and replayed

### Disadvantages

❌ **Up-front data gathering**: the shell may over-fetch because the core can't lazily ask for more
❌ **Boundary tax**: mapping between infrastructure records and core values is real code that must be written and maintained
❌ **Discipline-dependent**: nothing (in most languages) stops a "pure" function from sneaking in a clock read or a log write; the boundary erodes without review vigilance
❌ **Shell creep**: conditionals accrete in the shell one innocent `if` at a time; keeping it thin is an ongoing effort
❌ **Awkward fit for interactive I/O patterns**: multi-round-trip workflows need explicit decomposition that interface-based designs hide

## Practical Considerations

1. **Make the shell boring on purpose.** Review shell code for conditionals; each one is a candidate to move into the core (often by having the core return a richer decision value).
2. **Pass time and randomness in.** `now` and seeds are inputs. The moment the core reads a clock, determinism — and replayability — is gone.
3. **Split oversized sandwiches.** If a workflow needs mid-computation I/O, model it as two pure decisions with an effect between, not as a core that calls out.
4. **Define the boundary types deliberately.** Core input/output values are a public API; keep them free of infrastructure types (ORM entities, HTTP contexts, framework objects).
5. **Let failures be values.** Expected failures cross the boundary as data ([ROP](railway-oriented-programming.md)); reserve exceptions for panics in either layer.
6. **Enforce with structure where possible.** Separate modules/assemblies for core vs. shell, with the core forbidden from referencing I/O libraries, turn the convention into a compile-time check.

## References

### Primary Sources

- **Gary Bernhardt** (2012). "Functional Core, Imperative Shell." *Destroy All Software* screencast — the naming source, with a worked example.
- **Gary Bernhardt** (2012). "Boundaries." *SCNA* (also RailsConf 2013) — the canonical talk: values as boundaries, decisions vs. dependencies, the testing argument.
- **Mark Seemann** (2020). "Impureim sandwich." *blog.ploeh.dk* — names and elaborates the impure–pure–impure operational shape, with follow-ups on when the sandwich fails to fit.

### Background and Related

- **Alistair Cockburn** (2005). "Hexagonal Architecture (Ports and Adapters)." — the interface-based sibling.
- **Evan Czaplicki**. "The Elm Architecture." *Elm guide* — FCIS enforced by a language runtime.
- **Scott Wlaschin** (2018). *Domain Modeling Made Functional*. Pragmatic Bookshelf — combines FCIS layering with railway-oriented workflows in a full domain.
- **Kenneth Lange** (2019+). Articles on Functional Core, Imperative Shell in mainstream OO languages — practical adaptations outside FP-first ecosystems.
