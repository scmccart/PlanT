---
name: plant-embedding
description: 'Invoke when embedding PlanT, the lifted backward A* planner, in a host application: a .NET/C# app or game (the PlanT NuGet package), a Rust program (the plant-planner and plant-language crates), or a TypeScript/Node app (@scmccart/plant). Also when asked to "embed the planner", "load a .plant domain from code", "plan for a named goal", read a Plan or a PlanningFailure and its diagnostics, simulate or validate a plan against the current state, replan when the world drifts, write a document back to .plant text, install PlanT from GitHub Packages or a git tag, or add GOAP-style planning to a game loop or agent host. Covers PlanT 0.3.0. Skip for writing .plant clauses themselves (plant-language) and for installing the language server (plant-lsp).'
---

# Embedding the PlanT planner

PlanT is a planning library. A host gives it a world (a state of ground facts), operators, and a goal, and gets back a **plan**: an ordered list of ground operator instances with a total cost. PlanT does not execute plans. Running each step, watching the world, and deciding when to replan belong to the host.

This skill covers PlanT **0.3.0**, released for all three ports from one repository: https://github.com/scmccart/PlanT.

## Choosing a port

All three ports implement one design and pass one shared test corpus, so a domain plans the same way in each. Pick the port that matches the host's language.

| Host | Install | Reference |
|------|---------|-----------|
| .NET 10 / C# | NuGet package `PlanT` from the GitHub Packages NuGet feed (needs a token) | `references/dotnet.md` |
| Rust 1.85+ | git dependency on tag `rust-v0.3.0` (no token) | `references/rust.md` |
| TypeScript / Node, ESM | npm package `@scmccart/plant` from the GitHub Packages npm feed (needs a token) | `references/typescript.md` |

GitHub Packages asks for authentication even for a public repository. For NuGet and npm, the consumer needs a GitHub personal access token with the `read:packages` scope. The Rust crates are not on any registry; Cargo fetches them from the release tag.

Open the reference for the chosen port before writing code. Each one has the install step and a complete, compiled walk through the flow below.

## The common flow

Every port follows the same five steps, with the same names in each port's own casing.

1. **Load** a `.plant` text into a document. A document holds a state, a schema set, and a list of goals. Loading returns the document or a list of load errors.
2. **Plan** for one of the document's goals: pick it by name, then call the planner with the document's state and schemas and that goal. Always set a timeout: the default limit counts search nodes, not time.
3. **Read** the outcome: a success with the plan and diagnostics, or a failure with a kind and diagnostics.
4. **Simulate** the plan from a state to preview each step's effect. **Validate** it against the current state before or during execution. An invalid result is the signal to replan.
5. **Write** a document back to canonical `.plant` text, for example after replacing the state with the world as it is now.

The examples in every reference load this domain. Its goal is named `firewood`, and every port plans `GetAxe → ChopLog(oak) → MakeFirewood(oak)` at cost 7:

```plant
axeAvailable.
mature(oak).

operator GetAxe cost 2
    needs axeAvailable
    adds hasAxe.

operator ChopLog(?tree) cost 4
    needs mature(?tree), hasAxe
    adds log(?tree)
    drops mature(?tree).

operator MakeFirewood(?log)
    needs log(?log)
    adds hasFirewood.

firewood ?- hasFirewood.
```

This text is already in canonical layout, so loading it and writing it back gives the same text.

## Failures are values

Nothing in the flow throws or panics for an expected failure. Each step returns a value the host has to inspect:

- **Load** returns load errors. Each error has a **kind** named in the language design (`nonGroundFact`, `unexpectedToken`, `unboundEffectVariable`, ...), a 1-based **line** and **column** (the column counts Unicode code points), and a message. The errors have a **phase**. A syntax failure holds only the first error. A semantic failure holds every goal-naming and schema-registration error, sorted by position. This text fails with `nonGroundFact` at line 1, column 8, because a fact can't hold a variable:

  ```plant fails=nonGroundFact@1:8
  mature(?tree).
  ```

- **Plan** returns a failure with one of five kinds:
  - `searchExhausted`: this search found no plan.
  - `iterationLimitReached`, `timeoutReached`, `cancelled`: the search stopped early.
  - `ungroundPlanStep`: the only plans found leave an operator parameter unbound. The failure names the schema and the symbol.

  The failure carries diagnostics: nodes expanded, elapsed time, the closest goal set reached, its partial plan length, and whether the plan-length bound pruned anything. In release 0.3.0 and earlier, `searchExhausted` means "this search found no plan", **not** "the goal is unreachable". In later releases it means that no plan exists within the plan-length limit, unless the host sets `maxSelectionRevisits` (`0` gives the earlier search, with a faster "no"). A tripped limit or `ungroundPlanStep` never shows that a goal is impossible. See the planner design's boundary notes (link below) before telling a user a goal is impossible.
- **Simulate** returns a trace (every state, starting state first) or a failure naming the first step whose preconditions did not hold, the missing facts, and the states reached before it.
- **Validate** returns an answer, not an error: valid, `preconditionsNotMet` (with the first failing step and the missing facts), or `goalNotSatisfied` (every step still runs, but the goal no longer holds at the end).
- **Write** returns the text, or a write error (`unwritableName`, `unwritableVariable`, `unwritableCost`) for a document built in code that the language can't express, such as one with a host-computed cost.

Match on every case. Don't unwrap a result outside tests and throwaway scripts.

## The execution loop

A GOAP-style host runs this loop:

1. Plan for the current goal from the current state.
2. Before each step, validate the plan against the current state.
3. If it is valid, execute the next step in the host and update the state from the host's world.
4. If it is not valid, drop the plan and plan again from the current state.
5. Stop when the goal holds, or when planning fails and the host gives up.

Host actions map from each plan step's schema name and arguments, such as `ChopLog` with `oak`.

A goal can come back `iterationLimitReached`, or `searchExhausted` in release 0.3.0 and earlier, although it has a plan. If it has several conditions, plan them one at a time and replan from each resulting state. That is the same loop. A goal with one condition can fail this way too, most often when the operators move an agent around and carry things. Raising the limit rarely helps there: leave movement to the host. See [fetch-and-carry goals](https://github.com/scmccart/PlanT/blob/main/docs/guide/concepts.md#fetch-and-carry-goals).

## Gotchas

- **Goal names are optional with one goal.** With two or more goals, every goal must be named and the names must be distinct. Find a goal by name, not by index, once there is more than one.
- **States are immutable.** Adding or removing a fact returns a new state. Keep the host's current state in one variable and replace it.
- **The writer orders facts canonically** (by functor, then arity, then arguments), not in the order they were loaded or added.
- **Integers load as integers.** `count(3)` holds an integer constant (a `bigint` in TypeScript). `"3"` is a string.
- **Model-level errors surface at load.** An operator with an unbound effect variable, an unused parameter, or a duplicate signature fails to load as a semantic error. Fix the `.plant` text (see the `plant-language` skill). Don't work around it in host code.

## More depth

- Planner design (plan values, simulate and validate, search boundaries): https://github.com/scmccart/PlanT/blob/main/docs/designs/planner.md
- Language design (error kinds, canonical layout): https://github.com/scmccart/PlanT/blob/main/docs/designs/language.md
- The execution loop tutorial: https://github.com/scmccart/PlanT/blob/main/docs/guide/tutorials/05-execution-loop.md
- Performance controls (iteration cap, timeout, plan length, cancellation): https://github.com/scmccart/PlanT/blob/main/docs/guide/tutorials/04-performance-controls.md
