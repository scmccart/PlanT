# PlanT Hybrid Planner Design

**Document Type**: Design (Authoritative)  
**Last Updated**: 2026-07-04  
**Decision Record**: [ADR-0001](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md)

## Overview

PlanT's planner is a hybrid of three lineages, each contributing the layer it does best:

- **STRIPS** provides the representation: states as sets of ground facts under the closed-world assumption; operators as parameterized schemas with preconditions, an add list, and a delete list.
- **Prolog** provides the state engine: an indexed fact store whose query mechanism is unification, serving both application queries and the planner's precondition matching.
- **GOAP** provides the search discipline: backward (regressive) A\* with per-action numeric costs, bounded by per-session performance controls.

The unifying idea is **one engine**: the unification machinery the fact store needs anyway *is* the planner's inner loop. Matching a precondition, regressing a goal through an operator's effects, and answering an application query are all the same operation.

Theory background: [GOAP](../reference/goap.md) · [STRIPS](../reference/strips.md) · [Unification](../reference/unification.md).

## Architecture

```mermaid
graph TB
    App[Application / Agent]

    subgraph "PlanT"
        Planner["Planner<br/>(regressive A*)"]
        Operators["Operator Schemas<br/>(validation, instantiation)"]
        Unify["Unification Engine<br/>(terms, substitutions, MGU)"]
        Store["Fact Store<br/>(indexed ground facts,<br/>immutable states)"]
        Controls["Performance Controls<br/>(timeout, iteration caps)"]
    end

    App -->|"goal + options"| Planner
    App -->|"queries / assert / retract"| Store
    Planner --> Operators
    Planner --> Controls
    Planner -->|"precondition & goal matching"| Unify
    Store -->|"query = unify against index"| Unify

    style Unify stroke:#0077cc,stroke-width:3px
```

The unification engine has no dependencies; the fact store depends only on it; the planner depends on both. Each layer is independently testable, and the layering is identical in all three language implementations.

## Core Model

### Terms and Facts

A **term** is a constant, a variable, or a compound fact (functor + argument terms). PlanT restricts facts to be **flat**: arguments are constants or variables, never nested compound terms.

```plaintext
mature(oak3)          // ground fact — lives in the store
mature(?tree)         // pattern — appears in preconditions, goals, queries
at(agent, camp)       // multi-argument fact
axeAvailable          // zero-argument fact (propositional degenerate case)
```

Flatness is a deliberate simplification with two payoffs: the occurs check can be omitted from unification entirely (the infinite-term case cannot arise — see [Unification § Practical Considerations](../reference/unification.md#practical-considerations)), and facts map directly onto idiomatic native structures — C# tuples/record structs, TypeScript tuples, Rust enums — without recursive boxing.

### State

A state is an **immutable set of ground facts** under the closed-world assumption: absent means false. State transition is set arithmetic:

```plaintext
result = (state − deleteList) ∪ addList
```

Immutability with structural sharing between successive states makes plan simulation cheap, backtracking free (drop the newer state), and thread safety a non-issue.

Facts are **indexed by functor** (and optionally first argument), so matching `mature(?tree)` enumerates only `mature/1` facts, never the whole store.

### Operator Schemas

```plaintext
Operator: ChopLog(?tree)
  Cost:          4                    // or a cost function, see below
  Preconditions: mature(?tree), hasAxe
  Add:           log(?tree), felled(?tree)
  Delete:        mature(?tree)
```

Schemas are validated at registration, not at plan time:

1. **Bound effects**: every variable in the add/delete lists must appear in a parameter or precondition. An unconstrained effect variable would reach execution unbound — this is a definition error, rejected eagerly.
2. **Flat terms only**, per the term model above.

At each use during planning, a schema is **standardized apart** — its variables renamed with a fresh suffix (`?tree_17`) — so two instantiations of the same schema in one plan cannot cross-contaminate bindings.

**Cost** is either a static number or a host-supplied function receiving the candidate binding and current facts (so "cost = distance to `?tree`" is expressible). Cost functions are evaluated in two phases: once at instantiation time — when regression may not yet have bound every parameter, so the host should return a lower-bound estimate for unbound variables — to guide the search as the step's `g` contribution, and once more under the final ground bindings when a solution is extracted, so the plan reports the true cost of the steps it contains. Costs must be non-negative; A\*'s optimality guarantee depends on it.

Note for cost-function authors: standardize-apart renames a schema's variables per use but transfers the authored delegate unchanged, so a cost function cannot look up its own parameters by variable identity — the renamed identity does not exist when the delegate is written. It observes bindings through variables it *can* name, such as the goal's variables, which are never renamed: unification links goal variable → renamed schema variable → constant, and the substitution's chain-following `Walk` resolves the whole path (a constant once ground, still a variable during the estimate phase). Composing the renaming into the transferred delegate — so cost functions see their authored parameter names directly — is a candidate refinement to take up if real hosts hit this limit.

### Goals

A goal is a conjunction of facts, possibly with variables (read existentially):

```plaintext
Goal: hasFirewood                 // achieve this fact
Goal: log(?any) ∧ at(agent, camp) // some log exists AND agent is home
```

Goal *selection* is out of scope: per standard GOAP layering, the host application decides *which* goal to pursue; PlanT decides *how*.

### Substitutions and Rendering

A **substitution** is the immutable map of bindings the unifier builds and the planner threads through search; consumers read it through `Walk` (follow a variable's binding chain to a constant or an unbound variable) and `Apply`. What it means for two substitutions to be *equal* is defined by [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md), which every implementation follows and which the shared fixture under `fixtures/unification/` pins; this design does not restate it.

Every implementation renders a finite double — whether a constant or a cost value — the same way, so plan steps, diagnostics, and error messages read identically across ports:

- The digit string is the shortest one that round-trips.
- Zero, and any magnitude in `[1e-4, 1e17)`, renders as a plain decimal: `4.5`, `0.0001`, `10000000000000000`.
- Any other magnitude renders in scientific notation with an uppercase `E`, an explicit sign, and an exponent of at least two digits: `1E+17`, `1.5E+20`, `1E-05`, `5E-324`, `1.7976931348623157E+308`.
- Non-finite values, which only ever appear in rejection messages, render as `NaN`, `Infinity`, and `-Infinity`.
- Exact decimal ties (the value's exact expansion has one digit more than the shortest round-trip form, and that digit is 5) round to even, as .NET does. Known residual: at a few binade boundaries (2⁻²⁵ and 2⁻⁹⁵⁸ are the known cases) .NET 10 emits a string that does not parse back to the value; every port keeps the round-tripping digits there, so those values differ from .NET by one trailing digit.

This is .NET's invariant-culture `double.ToString()` form, adopted as the rule for every port so that the output existing hosts already see is unchanged.

## The Planning Algorithm

### Search Space

Regressive A\* over goal sets. A search node is:

```plaintext
Node:
  open       — goal conditions not yet accounted for
  protected  — conditions resolved directly against the initial state
  θ          — accumulated substitution
  plan       — operator instances in execution order
  g          — accumulated cost
```

From a node, the planner selects one open condition and branches on two kinds of move:

- **Resolve**: unify the condition with a fact in the initial state. The condition moves from `open` to `protected` — it is satisfied by the world as it already is, *provided no operator added later to the plan destroys it* (see clobber check below).
- **Regress**: unify the condition with an **add-list effect** of a standardized-apart operator schema. The condition is replaced in `open` by the operator's preconditions (with the unifier applied), the instantiated operator is **prepended** to the plan, and its cost added to `g`.

Every successful unification is one branch; multiple matching facts or operators are the search's choice points, managed by the A\* open list rather than explicit backtracking.

A node with an empty `open` set is a solution: `plan` (with `θ` applied) is already in execution order, because regression discovers actions goal-first and prepending reverses them as it goes.

### The Clobber Check

Regression's classic trap: an operator chosen to achieve one condition may **delete** another condition the plan still relies on. When regressing through operator `o`, the planner checks `o`'s delete list against every condition in `open ∪ protected` (under the current substitution). If a delete effect **unifies** with any of them, that branch is pruned.

Prune-on-unifiable is *sound but conservative*: it can reject a branch where the delete effect and the needed condition would ultimately bind to different objects. The complete alternative — carrying disequality constraints (`?x ≠ oak3`) through the search — is deliberately out of scope for v1; see Deferred.

### Pseudocode

```plaintext
plan(s0, schemas, goal, options):
  h(n) = count of conditions in n.open not satisfiable in s0     // heuristic
  open ← priority queue by f = g + h
  push(open, Node(open: goal, protected: {}, θ: {}, plan: [], g: 0))

  loop:
    if options exceeded (iterations, wall-clock):  return Failure(diagnostics)
    if open is empty:                              return Failure(no plan)
    n ← pop lowest f
    if n.open is empty:                            return Plan(apply(n.θ, n.plan), n.g)

    c ← select condition from n.open               // fewest-candidates-first

    // Move 1: RESOLVE against the initial state
    for fact in s0.candidates(c):                  // via functor index
      θ' ← unify(c, fact, n.θ)
      if θ' ≠ FAILURE:
        push(open, n with { open − c, protected + c, θ' })

    // Move 2: REGRESS through an operator that achieves c
    for schema in schemas:
      o ← standardizeApart(schema)
      for effect in o.add:
        θ' ← unify(c, effect, n.θ)
        if θ' = FAILURE:                       continue
        if clobbers(o.delete, n.open − c ∪ n.protected, θ'):  continue
        push(open, Node(
          open:      (n.open − c) ∪ o.preconditions,
          protected: n.protected,
          θ:         θ',
          plan:      [o] ++ n.plan,            // prepend ⇒ execution order
          g:         n.g + cost(o, θ', s0)))
```

### Heuristic and Ordering

- **h** counts open conditions not satisfiable in the initial state. It is fast, effective for GOAP-scale problems, and the standard choice — but not strictly admissible when one operator achieves several conditions at once, so plans are near-optimal rather than provably optimal. The heuristic is a pluggable strategy; hosts with stronger domain knowledge can substitute their own.
- **Condition selection** (`fewest-candidates-first`) shrinks the branching factor the same way most-constrained-variable ordering does in CSP solving.
- **Candidate ordering**: the store yields matching facts in host-controllable order (e.g., nearest-first), so the first branch explored is likely the best — turning backtracking from routine into rare.

### Worked Trace

```plaintext
Facts:   mature(oak3), mature(birch7), axeAvailable
Schemas: GetAxe            (pre: axeAvailable        → add: hasAxe)
         ChopLog(?tree)    (pre: mature(?tree), hasAxe → add: log(?tree) …)
         MakeFirewood(?log)(pre: log(?log)           → add: hasFirewood)
Goal:    hasFirewood

open: {hasFirewood}
  regress via MakeFirewood(?log)        plan: [MakeFirewood(?log)]
open: {log(?log)}
  regress via ChopLog(?tree)            θ: {?log ↦ ?tree}
open: {mature(?tree), hasAxe}           plan: [ChopLog(?tree), MakeFirewood(?tree)]
  resolve mature(?tree) ↦ mature(oak3)  θ: {…, ?tree ↦ oak3}   (choice point: birch7)
open: {hasAxe}                          protected: {mature(oak3)}
  regress via GetAxe                    plan: [GetAxe, ChopLog(oak3), MakeFirewood(oak3)]
open: {axeAvailable}
  resolve against fact                  protected: {mature(oak3), axeAvailable}
open: {} → SOLUTION

Plan: GetAxe → ChopLog(oak3) → MakeFirewood(oak3)     cost: 2 + 4 + 1 = 7
```

The binding `?tree ↦ oak3`, chosen when a precondition met a fact, is threaded through every step — the plan itself records which tree gets chopped.

## Performance Controls

Planning is bounded per invocation via options supplied by the host:

```plaintext
PlannerOptions:
  maxIterations   — cap on node expansions
  timeout         — wall-clock budget
  maxPlanLength   — cap on operators per plan (prunes runaway regressions)
```

Exceeding any bound is **graceful**: the planner returns a failure result carrying diagnostics (nodes expanded, deepest goal set reached, elapsed time, which bound tripped) rather than throwing. Cooperative cancellation takes the same exit: a host-supplied cancellation token is polled at the bound checkpoint and reports as a distinct failure kind with the same diagnostics, never as an exception ([ADR-0002](../adr/0002-bounded-search-exits-are-failure-values.md)). Unsolvable goals are discovered by search exhaustion under these same bounds — the planner has no analytic unreachability detection (accepted in ADR-0001).

## Plan Output and Execution

A plan is a value: an ordered list of **ground operator instances** (name + bindings) with the total cost. PlanT does not execute plans — execution, replanning triggers, and movement belong to the host (see [GOAP § Integration with FSMs](../reference/goap.md#integration-with-finite-state-machines)). Two helpers support the host's execution loop:

- **simulate(state, plan)** — applies the plan's effects step by step, returning each intermediate state (debugging, UI previews).
- **validate(state, plan)** — checks the plan's preconditions still hold against a *current* state; a false result is the host's replan signal.

## Cross-Language Strategy

The conceptual model — terms, unification, store, regression — is identical across .NET, TypeScript, and Rust; APIs are idiomatic per ecosystem. Consistency is enforced by a **shared conformance corpus**: planning problems (facts, schemas, goal, options) and expected outcomes expressed as language-neutral data files, run by every implementation's test suite. A behavioral divergence between implementations is a failing test, not a documentation footnote.

## Deferred

Explicitly out of scope for v1, each requiring an ADR to introduce:

- **Planning-graph optimization layer** (deferred by ADR-0001; representation and store are unaffected if added).
- **Disequality constraints** in the clobber check (completeness over conservatism).
- **STRIPS extensions**: conditional effects, negative preconditions, numeric fluents, durative actions — extend along ADL/PDDL lines when a real use case demands it, not speculatively.
- **Multi-agent coordination** and goal arbitration/utility systems.
