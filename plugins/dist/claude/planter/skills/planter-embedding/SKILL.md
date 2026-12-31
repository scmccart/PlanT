---
name: planter-embedding
description: 'Invoke when embedding Planter, the A* planner over a Prolog-style fact store, in a host application: a .NET/C# app or game (the Planter NuGet package), a Rust program (the planter-planner and planter-language crates), or a TypeScript/Node app (@scmccart/planter). Also when asked to "embed the planner", "load a .plant domain from code", "plan for a named goal", read a Plan or a PlanningFailure and its diagnostics, bound a planning call, watch the search with an observer, simulate or validate a plan against the current state, replan when the world drifts, write a document back to .plant text, install Planter from GitHub Packages or a git tag, or add GOAP-style planning to a game loop or agent host. Covers Planter 0.4.0. Skip for writing .plant clauses themselves (planter-language) and for installing the language server (planter-lsp).'
---

# Embedding the Planter planner

Planter is a planning library. A host gives it a world (a state of ground facts), operators, and a goal, and gets back a **plan**: an ordered list of ground operator instances with a total cost. Planter does not execute plans. Running each step, watching the world, and deciding when to replan belong to the host.

This skill covers Planter **0.4.0**, released for all three ports from one repository: https://github.com/scmccart/Planter.

## Choosing a port

All three ports implement one design and pass one shared test corpus, so a domain plans the same way in each. Pick the port that matches the host's language.

| Host | Install | Reference |
|------|---------|-----------|
| .NET 10 / C# | NuGet package `Planter` from the GitHub Packages NuGet feed (needs a token) | `references/dotnet.md` |
| Rust 1.85+ | git dependency on tag `rust-v0.4.0` (no token) | `references/rust.md` |
| TypeScript / Node, ESM | npm package `@scmccart/planter` from the GitHub Packages npm feed (needs a token) | `references/typescript.md` |

GitHub Packages asks for authentication even for a public repository. For NuGet and npm, the consumer needs a GitHub personal access token with the `read:packages` scope. The Rust crates are not on any registry; Cargo fetches them from the release tag.

Open the reference for the chosen port before writing code. Each one has the install step and a complete, compiled walk through the flow below.

## The common flow

Every port follows the same five steps, with the same names in each port's own casing.

1. **Load** a `.plant` text into a document. A document holds a state, a schema set, and a list of goals. Loading returns the document or a list of load errors.
2. **Plan** for one of the document's goals: pick it by name, then call the planner with the document's state and schemas and that goal. Always set a timeout: the default limits count search nodes, not time.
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

- **Plan** returns a failure with one of six kinds:
  - `searchExhausted`: with default options, no plan exists. If the host sets a plan-length limit, no plan exists within it. If the host limits selection revisits, it means only that this search found no plan.
  - `iterationLimitReached`, `nodeLimitReached`, `timeoutReached`, `cancelled`: the search stopped early.
  - `ungroundPlanStep`: the only plans found leave an operator parameter unbound. The failure names the schema and the symbol.

  The failure carries diagnostics: nodes expanded, nodes created, elapsed time, the closest goal set reached, its partial plan length, and whether the plan-length bound pruned anything. A tripped limit or `ungroundPlanStep` never shows that a goal is impossible. See the planner design's boundary notes (link below) before telling a user a goal is impossible.
- **Simulate** returns a trace (every state, starting state first) or a failure naming the first step whose preconditions did not hold, the missing facts, and the states reached before it.
- **Validate** returns an answer, not an error: valid, `preconditionsNotMet` (with the first failing step and the missing facts), or `goalNotSatisfied` (every step still runs, but the goal no longer holds at the end).
- **Write** returns the text, or a write error (`unwritableName`, `unwritableVariable`, `unwritableCost`) for a document built in code that the language can't express, such as one with a host-computed cost.

Match on every case. Don't unwrap a result outside tests and throwaway scripts.

## Bounding a call

Every bound is an option of the planning call. The names below are the TypeScript ones; each reference gives its port's own.

| Option | Default | What it bounds |
|--------|---------|----------------|
| `maxIterations` | 20,000 | Nodes taken off the open list and expanded. |
| `maxNodesCreated` | 200,000 | Nodes put on the open list. This is the one that limits memory, because one expansion can create thousands of nodes. It counts nodes, not bytes. |
| timeout | none | Time. Set it in every host: neither count bounds how long a call takes. |
| `maxPlanLength` | none | Steps in a plan. Longer plans are never found, and the search gets much smaller. |
| `maxSelectionRevisits` | none | How often a path may work on a condition other than the one the planner prefers. |

Leave `maxSelectionRevisits` unset unless the host polls many goals and needs a fast "no". Unset, the search runs in passes that share the iteration limit, each trying more alternatives, and a goal with no plan can take long to report or end at a limit. `0` runs the first pass only: a "no" usually comes sooner, but some plans are missed, such as many that fetch something and come back.

Set `maxPlanLength` a little above the longest useful plan whenever you know it. In a two-place world, fetching a key and coming back (three steps) took 5,027 expanded nodes without a limit and 43 with a limit of 4.

Raising a limit is right for a search known to be large. For a goal that keeps hitting one, change the model first (see the `planter-language` skill's modeling reference).

## Choosing the search (releases after 0.4.0)

Release 0.4.0 has one search, backward from the goal, and everything else on this page describes it. In later releases the host names a **strategy** in the planner options. Check the installed version before using this section.

| Strategy | Searches | Cheapest plan | Finds a plan if there is one | `searchExhausted` proves there is none |
|---|---|---|---|---|
| `forward`, the default | from the state | yes | yes | yes |
| `forwardFast` | from the state | no | yes | yes |
| `backward` | from the goal | no | not always | yes, unless selection revisits are limited |

The answers hold when no limit trips. What changes for a host that upgrades:

- **The default call searches forward.** To keep the search of 0.4.0, name it: `PlanningStrategy.Backward` (.NET), `PlanningStrategy::backward()` (Rust), `planner.PlanningStrategy.backward()` (TypeScript).
- **Four settings move onto `backward`**: the heuristic, the candidate ordering, `branchOverTiedConditions`, and `maxSelectionRevisits`. A forward search has no use for them. State which object is better through costs.
- **Two new failure kinds.** `strategyCannotHandleModel` from a forward strategy names an operator with a parameter that none of its preconditions mentions: bind it with a `needs` fact, or name `backward`. From `backward` it means that the model has [numbers](#models-with-numbers). `groundStepLimitReached` means that the model and state give more steps than `maxGroundSteps` (default 500,000): narrow an operator that has many parameters, raise the limit, or name `backward`.
- **A cost function gets the step's arguments** and the start state, not a substitution. Ask for an argument by its parameter's name, without the `?`. Under `backward` an argument can be not yet known: return the least the step could cost.
- **Only `backward` reports events** to an observer.
- **Movement and fetch-and-carry goals** that end at a limit in 0.4.0 are what `forward` is best at. Try it before changing the model.

### Models with limits

A later release also lets a model state limits (`limit 1 at(robot, ?place).`, see the `planter-language`
skill). The planner trusts them under every strategy, so a host sees two new things:

- **A new failure kind, `limitBroken`**: a limit is false, because the start facts break it or because
  the plan that was found passes through a state that does. The failure's `breach` holds the limit, the
  facts, and, for a plan, the step. No plan is returned. It is a mistake in the model or in the state
  the host built, so report it. Do not retry.
- **`searchExhausted` without a search**: the goal itself breaks a limit. `impossibleBy` (`ImpossibleBy`
  in .NET, `impossible_by()` in Rust) names it. It is empty when a search gave the answer.

Any `searchExhausted` for a model with limits is only as true as the limits are. An observer of the
`backward` search can also see a candidate rejected with `breaksLimit`.

### Models with numbers

A later release also lets operators and goals compare numbers (`?a >= 1`) and lets `adds` hold sums
(`hp(?e, ?h - 3)`, see the `planter-language` skill). For a host this means:

- **Plan with `forward` or `forwardFast`.** `backward` refuses the model before it searches, with
  `strategyCannotHandleModel`. The failure's `refusal` names the operator, or no operator when it is the
  goal that compares.
- **Always set a timeout.** With numbers that can rise for ever, neither the iteration limit nor
  `maxGroundSteps` bounds how long a call takes, and a goal with no plan ends at a limit.
- **Expect to replan.** A plan's steps hold exact numbers. When health changes by one, validate reports
  `preconditionsNotMet`, although the same actions might still do. Plan again from the current state.
- **Add numbers to the state as integers**, and always the same kind for one predicate: `4` and `4.0`
  are different facts.
- **An operator's add list holds effects**, which are facts or facts with a sum. This matters only to a
  host that reads operators. The steps of a plan hold plain facts.

### When `backward` is still worth timing

`backward` can still be faster in a very large state when a few steps reach the goal and nothing has to move about, because a forward search lists every step that could apply on each call. Time both before choosing it. Set a timeout under every strategy.

## Watching the search

To see why a goal fails or a search is large, pass an **observer**. The planner calls it with one event for each thing the search does, in order, before the call returns:

- `passStarted`: the search starts again from the goal, allowing more alternatives. The first pass is not announced.
- `nodeCreated`: a node with its parent, the move that reached it, its open conditions, cost so far (`g`), estimate (`h`), and plan length. A pass's root has no parent and no move.
- `nodeExpanded`: a node was taken off the open list.
- `conditionSelected`: the condition worked on. If no node or rejection follows for it, nothing could supply it. `alternative` is true when it is not the preferred condition.
- `candidateRejected`: a fact or operator that matched but was discarded, and why: `deletesNeeded`, `violatesConstraint`, or `planLengthLimit`.
- `solutionAccepted`: the node whose plan is returned.
- `solutionSkipped`: a node with nothing left open whose plan has a step that is not ground.

Rules for a host:

- Observing never changes the result. To stop the search from an observer, cancel the call.
- The observer runs inside the call, so its time counts toward the timeout. Leave it off in production loops.
- An exception or panic in the observer escapes the planning call. It does not become a failure value.
- A goal that already holds is not searched for, so it gives no events.
- Ignore event kinds and rejection reasons you don't know. Later versions may add some.

## The execution loop

A GOAP-style host runs this loop:

1. Plan for the current goal from the current state.
2. Before each step, validate the plan against the current state.
3. If it is valid, execute the next step in the host and update the state from the host's world.
4. If it is not valid, drop the plan and plan again from the current state.
5. Stop when the goal holds, or when planning fails and the host gives up.

Host actions map from each plan step's schema name and arguments, such as `ChopLog` with `oak`.

A goal can come back `iterationLimitReached` or `nodeLimitReached` although it has a plan. If it has several conditions, plan them one at a time and replan from each resulting state. That is the same loop. A goal with one condition can fail this way too, most often when the operators move an agent around and carry things. Raising the limit rarely helps there: leave movement to the host. See [fetch-and-carry goals](https://github.com/scmccart/Planter/blob/main/docs/guide/concepts.md#fetch-and-carry-goals).

## Gotchas

- **Goal names are optional with one goal.** With two or more goals, every goal must be named and the names must be distinct. Find a goal by name, not by index, once there is more than one.
- **States are immutable.** Adding or removing a fact returns a new state. Keep the host's current state in one variable and replace it.
- **The writer orders facts canonically** (by functor, then arity, then arguments), not in the order they were loaded or added.
- **Integers load as integers.** `count(3)` holds an integer constant (a `bigint` in TypeScript). `"3"` is a string.
- **Upgrading a host from 0.3.** Add a case for the new failure kind `nodeLimitReached`. A goal with no plan can now take longer to report, and can end at a limit where it used to be `searchExhausted`. Setting `maxSelectionRevisits` to `0` turns the revisits off. Where several facts match a condition, they are now tried in a fixed order, so a different plan of the same goal can come back.
- **Model-level errors surface at load.** An operator with an unbound effect variable, an unused parameter, or a duplicate signature fails to load as a semantic error. Fix the `.plant` text (see the `planter-language` skill). Don't work around it in host code.

## More depth

- Planner design (plan values, simulate and validate, search boundaries): https://github.com/scmccart/Planter/blob/main/docs/designs/planner.md
- Language design (error kinds, canonical layout): https://github.com/scmccart/Planter/blob/main/docs/designs/language.md
- The execution loop tutorial: https://github.com/scmccart/Planter/blob/main/docs/guide/tutorials/05-execution-loop.md
- Performance controls (iteration and node limits, timeout, plan length, revisits, cancellation): https://github.com/scmccart/Planter/blob/main/docs/guide/tutorials/04-performance-controls.md
