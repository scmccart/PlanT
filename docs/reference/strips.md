# STRIPS

**Document Type**: General Reference (Theory)  
**Last Updated**: 2026-07-04

## Purpose

This document explains **STRIPS** (Stanford Research Institute Problem Solver) — both the 1971 planner and, more importantly, the **representation language** it introduced, which remains the foundation of practically every planning system since, including GOAP. It is a companion to [GOAP](goap.md) (the game-AI planning pattern built on STRIPS ideas) and [Unification](unification.md) (the variable-binding mechanism for parameterized operators).

Like the other references, this document is theory only — independent of any specific engine or implementation.

---

## Table of Contents

- [What is STRIPS?](#what-is-strips)
- [The STRIPS Representation](#the-strips-representation)
  - [States](#states)
  - [Operators](#operators)
  - [Goals](#goals)
- [The Closed-World Assumption](#the-closed-world-assumption)
- [The STRIPS Assumption and the Frame Problem](#the-strips-assumption-and-the-frame-problem)
- [Applying an Operator](#applying-an-operator)
- [The Original STRIPS Algorithm](#the-original-strips-algorithm)
- [Representation vs. Search](#representation-vs-search)
- [Expressiveness Limits and Descendants](#expressiveness-limits-and-descendants)
- [Relationship to GOAP](#relationship-to-goap)
- [References](#references)

## What is STRIPS?

STRIPS was developed by Richard Fikes and Nils Nilsson at SRI in 1971 to control **Shakey**, the first mobile robot to reason about its own actions. It contributed two separable things:

1. **A representation**: states as sets of facts; actions as operators with preconditions, an add list, and a delete list. This is the part that endured — "STRIPS" today usually means this representation, not the original program.
2. **A planning algorithm**: goal-stack search with means-ends analysis. This part was superseded decades ago, but the representation it operated on is still how planners — including GOAP planners — model the world.

## The STRIPS Representation

### States

A state is a **set of ground facts** (predicates applied to specific objects):

```plaintext
State = {
  mature(oak3),
  mature(birch7),
  sapling(pine1),
  axeAvailable,
  at(agent, camp)
}
```

Zero-argument facts (`axeAvailable`) are permitted — a propositional key-value world state is just the degenerate case of a STRIPS state.

### Operators

An **operator** (what GOAP calls an action) is a schema with:

- **Parameters**: variables the operator ranges over
- **Preconditions**: facts that must hold in the state for the operator to apply
- **Add list**: facts the operator makes true
- **Delete list**: facts the operator makes false

```plaintext
Operator: ChopLog(?tree)
  Preconditions: mature(?tree), hasAxe
  Add:           log(?tree), felled(?tree)
  Delete:        mature(?tree)
```

Parameters were part of STRIPS from the beginning — operators are **lifted** by default, and applying one means choosing a binding for its variables (see [Unification](unification.md)). A fully bound operator (`ChopLog(oak3)`) is called a **ground instance**.

### Goals

A goal is a **conjunction of facts** the agent wants to hold:

```plaintext
Goal: hasFirewood ∧ at(agent, camp)
```

Goals may contain variables, read existentially: `log(?any)` means "some log exists" — the planner is free to choose which.

## The Closed-World Assumption

A STRIPS state lists only what is **true**. Anything not in the set is assumed **false** — there is no explicit negation in the state. This is the **closed-world assumption (CWA)**:

```plaintext
State = { mature(oak3) }

mature(oak3)   → true   (present)
mature(birch7) → false  (absent)
felled(oak3)   → false  (absent)
```

The CWA is what makes fact-set states compact and fast to query, but it demands discipline: the state must actually contain every fact that matters. A fact the world "knows" but the state omits is simply false to the planner.

## The STRIPS Assumption and the Frame Problem

The **frame problem** is a classic difficulty in logical reasoning about action: after an action, how do you know everything that *didn't* change? Naively, every operator would need axioms asserting that chopping a tree does not move the agent, does not consume the axe, does not affect other trees, and so on — an unbounded list.

The **STRIPS assumption** dissolves this by fiat:

> An operator changes *exactly* the facts in its add and delete lists. Every other fact persists unchanged.

This single convention is the reason the representation is practical. It is also a genuine modeling commitment: side effects that the designer forgets to put in the add/delete lists simply do not happen in the planner's model, and the plan will be wrong when executed. (GOAP inherits this property — see the "Stale State" and effect-modeling pitfalls in the [GOAP reference](goap.md#common-pitfalls).)

## Applying an Operator

Applying a ground operator instance to a state is pure set arithmetic:

```plaintext
result = (state − deleteList) ∪ addList
```

Worked example:

```plaintext
State:  { mature(oak3), mature(birch7), hasAxe }

Apply:  ChopLog(oak3)
  Delete: mature(oak3)
  Add:    log(oak3), felled(oak3)

Result: { mature(birch7), hasAxe, log(oak3), felled(oak3) }
```

Because states are just sets, this operation is cheap, easily made immutable (structural sharing between successive states), and trivially reversible for backtracking — properties that matter a great deal to planner implementations.

## The Original STRIPS Algorithm

The 1971 program searched with a **goal stack** and **means-ends analysis**: pop an unsatisfied goal, find an operator whose add list achieves it, push that operator's preconditions as new sub-goals, repeat. It solved goals one at a time, largely independently.

That independence is its famous weakness, exhibited by the **Sussman anomaly** (a three-block stacking problem): solving goal A can destroy already-achieved goal B, and a goal-at-a-time planner either loops or produces wasteful plans because the goals must be **interleaved** to be solved optimally. Modern planners — heuristic state-space search, partial-order planning, GraphPlan-family planners — all exist substantially because of this class of problem.

The lesson for any new planner: the STRIPS *representation* is sound; the goal-at-a-time *search* is what you should not copy.

## Representation vs. Search

The enduring insight of the field is that these are independent layers:

| Layer | STRIPS' contribution | Modern choices |
|---|---|---|
| **Representation** | Fact-set states, operators with preconditions/add/delete, CWA, STRIPS assumption | Still STRIPS (or an extension of it) almost everywhere |
| **Search** | Goal-stack, means-ends analysis | Forward/backward A\* (GOAP), planning-graph expansion and extraction (GraphPlan), partial-order planning, heuristic forward search (FF, Fast Downward) |

Any search strategy can drive a STRIPS-represented domain. This is why a planner can meaningfully be a *hybrid*: it commits to STRIPS representation once, then mixes or swaps search techniques above it.

## Expressiveness Limits and Descendants

Pure STRIPS deliberately cannot express several things:

- **Conditional effects** — "opening the container yields loot *only if* it is untrapped" requires two operators, or an extension
- **Negative preconditions** — "requires *not* burning" (some formulations allow it; the original did not)
- **Quantified goals/effects** — "fell *all* mature trees"
- **Numeric state** — health, ammo counts, resource quantities (facts are boolean by presence/absence)
- **Durative/temporal actions** — everything is instantaneous

These gaps produced its descendants: **ADL** (1987) added conditional effects, negation, and quantification; **PDDL** (1998) standardized the family into the language used by planning competitions ever since, with typed parameters, numeric fluents, and durative actions in later versions. When a design needs one of the features above, the ADL/PDDL literature usually already has the canonical answer — extend deliberately rather than invent.

## Relationship to GOAP

GOAP is best understood as **propositional STRIPS plus costs, under real-time constraints**:

| STRIPS concept | GOAP equivalent |
|---|---|
| Fact-set state | Key-value world state (booleans) |
| Operator | Action |
| Preconditions | Preconditions |
| Add / delete lists | Effects (setting keys true/false) |
| Uniform action cost | Per-action numeric cost |
| Parameterized operators | **Dropped** — replaced by procedural preconditions and target fields |

The parameters are the notable loss: game GOAP flattened STRIPS' lifted operators into propositional actions for speed, pushing object selection into imperative code. Restoring them — [lifted planning](goap.md#variables-and-lifted-planning) with [unification](unification.md) — is a return to what STRIPS could already express in 1971.

## References

- **Fikes, R. E., & Nilsson, N. J.** (1971). "STRIPS: A new approach to the application of theorem proving to problem solving." *Artificial Intelligence*, 2(3-4), 189-208. [The original paper]
- **Sussman, G. J.** (1975). *A Computer Model of Skill Acquisition*. [Source of the Sussman anomaly, the canonical goal-interleaving counterexample]
- **Pednault, E. P. D.** (1989). "ADL: Exploring the middle ground between STRIPS and the situation calculus." [Conditional effects, negation, quantification]
- **McDermott, D., et al.** (1998). "PDDL — The Planning Domain Definition Language." [Standardized descendant used by the planning community]
- **Russell, S., & Norvig, P.** *Artificial Intelligence: A Modern Approach*. Classical planning chapters. [Textbook treatment of STRIPS representation, the frame problem, and successor algorithms]
