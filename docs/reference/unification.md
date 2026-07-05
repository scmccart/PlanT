# Unification

**Document Type**: General Reference (Theory)  
**Last Updated**: 2026-07-04

## Purpose

This document explains **unification** — the variable-binding mechanism from logic programming that lifted planners use to match parameterized actions against a fact-based world state. It is a companion to [GOAP](goap.md) (specifically its [Variables and Lifted Planning](goap.md#variables-and-lifted-planning) section) and [STRIPS](strips.md) (whose parameterized operators are what unification binds): those documents cover planning representation and search; this one covers the matching machinery they depend on.

Like the GOAP reference, this document is theory only — independent of any specific engine or implementation.

---

## Table of Contents

- [What is Unification?](#what-is-unification)
- [Terms](#terms)
- [Substitutions](#substitutions)
- [The Most General Unifier](#the-most-general-unifier)
- [The Unification Algorithm](#the-unification-algorithm)
- [Worked Examples](#worked-examples)
- [Unification in Planning](#unification-in-planning)
  - [Precondition Matching](#precondition-matching)
  - [Binding Propagation](#binding-propagation)
  - [Choice Points and Backtracking](#choice-points-and-backtracking)
  - [Standardizing Apart](#standardizing-apart)
  - [Goal Regression](#goal-regression)
- [Practical Considerations](#practical-considerations)
- [References](#references)

## What is Unification?

Unification answers one question: **can two terms be made identical by substituting terms for variables — and if so, what is the substitution?**

```plaintext
Unify: mature(?tree)  with  mature(oak3)
Result: SUCCESS, substitution { ?tree ↦ oak3 }

Unify: mature(?tree)  with  sapling(pine1)
Result: FAILURE (different predicates — no substitution can help)
```

It is a purely syntactic operation — no evaluation, no world knowledge — which is exactly what makes it fast and predictable enough to sit in a planner's inner loop.

**Notation**: this document prefixes variables with `?` (`?tree`, `?who`). Prolog instead capitalizes variables (`Tree`); the concept is identical.

## Terms

Unification operates on **terms**, of three kinds:

| Kind | Examples | Meaning |
|---|---|---|
| **Constant** | `oak3`, `agent`, `42` | Names a specific object or value |
| **Variable** | `?tree`, `?who` | Placeholder that can be bound to any term |
| **Compound term** | `mature(oak3)`, `at(agent, camp)`, `holds(agent, ?item)` | A functor (predicate name) applied to argument terms |

A term containing no variables is **ground**. World-state facts are always ground (`mature(oak3)`); action preconditions and effects typically are not (`mature(?tree)`).

## Substitutions

A **substitution** θ (theta) is a set of variable bindings:

```plaintext
θ = { ?tree ↦ oak3, ?who ↦ agent }
```

**Applying** a substitution replaces every bound variable with its term:

```plaintext
apply(chopped(?tree, ?who), θ)  =  chopped(oak3, agent)
```

Bindings may chain — `{ ?x ↦ ?y, ?y ↦ oak3 }` — so applying a substitution involves *walking* (dereferencing) bindings until a constant or unbound variable is reached. Two terms **unify** exactly when some substitution makes them identical after application.

## The Most General Unifier

Two terms may have many unifiers. For `p(?x, ?y)` and `p(?y, ?z)`:

```plaintext
θ₁ = { ?x ↦ oak3, ?y ↦ oak3, ?z ↦ oak3 }   works, but over-commits
θ₂ = { ?x ↦ ?y, ?y ↦ ?z }                   works, commits to nothing extra
```

θ₂ is the **most general unifier (MGU)**: every other unifier can be obtained from it by further substitution. Unification algorithms return the MGU, and planners rely on that property — binding a variable earlier than necessary would silently discard valid plans.

## The Unification Algorithm

The classic recursive algorithm (Robinson, 1965):

```plaintext
unify(a, b, θ):
  a ← walk(a, θ)                     // dereference existing bindings
  b ← walk(b, θ)
  if a == b:                          return θ          // already identical
  if a is a variable:                 return bind(a, b, θ)
  if b is a variable:                 return bind(b, a, θ)
  if a, b are compound terms
     with same functor and arity:
    for each argument pair (aᵢ, bᵢ):
      θ ← unify(aᵢ, bᵢ, θ)
      if θ == FAILURE:                return FAILURE
    return θ
  return FAILURE                      // constant mismatch or functor/arity mismatch

bind(v, t, θ):
  if occursIn(v, t, θ):               return FAILURE    // occurs check, see below
  return θ ∪ { v ↦ t }
```

Key properties:

- **Threaded substitution**: θ accumulates across recursive calls, so a binding made while unifying the first argument constrains the second (`at(?x, ?x)` vs `at(axe1, shed)` fails: `?x` cannot be both).
- **Occurs check**: binding `?x` to a term *containing* `?x` (e.g., `?x ↦ f(?x)`) would create an infinite term. The check prevents this. Prolog skips it by default for speed; planners whose facts are flat (no nested compound arguments) can safely do the same, because the situation cannot arise.
- **Failure is a result, not an error**: the planner treats failure as "this action/fact pairing is not viable — try the next candidate."

## Worked Examples

| Term A | Term B | Result |
|---|---|---|
| `oak3` | `oak3` | SUCCESS, `{}` (no bindings needed) |
| `oak3` | `birch7` | FAILURE (distinct constants) |
| `?tree` | `oak3` | SUCCESS, `{ ?tree ↦ oak3 }` |
| `?x` | `?y` | SUCCESS, `{ ?x ↦ ?y }` (variables can bind to variables) |
| `mature(?tree)` | `mature(oak3)` | SUCCESS, `{ ?tree ↦ oak3 }` |
| `mature(?tree)` | `sapling(oak3)` | FAILURE (functor mismatch) |
| `at(?x, ?x)` | `at(axe1, shed)` | FAILURE (`?x` bound to `axe1`, then can't match `shed`) |
| `holds(?who, ?item)` | `holds(agent, axe1)` | SUCCESS, `{ ?who ↦ agent, ?item ↦ axe1 }` |
| `?x` | `f(?x)` | FAILURE (occurs check) |

## Unification in Planning

Unification is what turns a parameterized action schema into a concrete plan step. The subsections below use this running domain (shared with the [GOAP reference](goap.md)):

```plaintext
Facts:    mature(oak3), mature(birch7), sapling(pine1), axeAvailable

Action: GetAxe
  Preconditions: axeAvailable
  Effects:       add hasAxe

Action: ChopLog(?tree)
  Preconditions: mature(?tree), hasAxe
  Effects:       add log(?tree), felled(?tree)
                 remove mature(?tree)

Action: MakeFirewood(?log)
  Preconditions: log(?log)
  Effects:       add hasFirewood

Goal: hasFirewood
```

### Precondition Matching

To check whether `ChopLog(?tree)` is applicable, the planner unifies each precondition against the fact base. `mature(?tree)` unifies with `mature(oak3)` **and** with `mature(birch7)` — each successful unification yields a candidate binding, and each binding is a separate branch of the search.

### Binding Propagation

A binding applies to *every* occurrence of the variable, not just the precondition that produced it. Choosing `{ ?tree ↦ oak3 }` instantiates the whole schema:

```plaintext
ChopLog(oak3)
  Preconditions: mature(oak3), hasAxe
  Effects:       add log(oak3), felled(oak3)
                 remove mature(oak3)
```

This is how the plan "communicates which tree was chopped": the effect `log(oak3)` enters the projected state, where `MakeFirewood(?log)`'s precondition `log(?log)` will later unify with it, binding `?log ↦ oak3`. The chain of bindings threads the specific object through the entire plan.

### Choice Points and Backtracking

Where several facts unify with one precondition, the planner records a **choice point**. If the branch built from `{ ?tree ↦ oak3 }` later fails (or proves more expensive), the planner backtracks — discards every binding made after the choice point — and retries with `{ ?tree ↦ birch7 }`. Binding-ordering heuristics (try the nearest/cheapest candidate first) make the first branch explored likely to be the best one.

### Standardizing Apart

If the same schema appears twice in one plan (chop two trees), its variables must be renamed per use — `ChopLog(?tree₁)`, `ChopLog(?tree₂)` — before unification. Skipping this **standardize-apart** step makes independent uses share bindings and silently forbids valid plans (both steps forced onto the same tree).

### Goal Regression

In backward (regressive) search, unification also drives goal decomposition: to achieve `log(?log)`, the planner unifies the goal against action *effects*. `log(?log)` unifies with `ChopLog(?tree)`'s effect `log(?tree)` under `{ ?log ↦ ?tree }`, so `ChopLog`'s preconditions — with that binding applied — become the new sub-goals. A full regression of the running example:

```plaintext
Goal: hasFirewood
  ← MakeFirewood(?log)          sub-goal: log(?log)
  ← ChopLog(?tree)              unify log(?log) with log(?tree): { ?log ↦ ?tree }
                                sub-goals: mature(?tree), hasAxe
  mature(?tree)                 unify against facts: ?tree ↦ oak3 (choice point: birch7)
  hasAxe ← GetAxe               sub-goal: axeAvailable — holds in current state ✓

Plan (reversed into execution order):
  GetAxe → ChopLog(oak3) → MakeFirewood(oak3)
```

## Practical Considerations

1. **Index the fact base**: matching `mature(?tree)` should not scan every fact. Index facts by predicate name (and optionally first argument) so unification only sees plausible candidates.
2. **Flat facts let you skip the occurs check**: if fact arguments are always constants (no nested compound terms), the occurs check can never trigger — omit it, as Prolog does by default.
3. **Choose a binding representation deliberately**: immutable substitution maps make backtracking trivial (drop the newer map) and suit immutable-state designs; the mutable alternative (bind in place, undo via a trail, as Prolog does) is faster but harder to make thread-safe.
4. **Standardize apart eagerly**: rename schema variables at every instantiation, not just when a clash is noticed — clashes are silent wrong-answer bugs, not errors.
5. **Order choice points by heuristic**: the planner will explore the first unifying fact first; presenting candidates in cost/distance order turns backtracking from routine into rare.
6. **Beware unbound variables in effects**: an effect variable that appears in no precondition (e.g., `add log(?where)` with `?where` never constrained) reaches execution unbound. Validate schemas so every effect variable is bound by some precondition or parameter.

## References

- **Robinson, J. A.** (1965). "A Machine-Oriented Logic Based on the Resolution Principle." *Journal of the ACM*, 12(1), 23–41. [Origin of the unification algorithm and MGU]
- **Russell, S., & Norvig, P.** *Artificial Intelligence: A Modern Approach*. Chapters on first-order logic and classical planning cover unification, lifted inference, and goal regression.
- **Fikes, R. E., & Nilsson, N. J.** (1971). "STRIPS: A new approach to the application of theorem proving to problem solving." *Artificial Intelligence*, 2(3-4), 189-208. [Parameterized operators in planning]
- **Sterling, L., & Shapiro, E.** *The Art of Prolog*. [Unification as the execution mechanism of a logic programming language]
