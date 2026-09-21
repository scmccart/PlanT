# PlanT Hybrid Planner Design

**Document Type**: Design (Authoritative)  
**Last Updated**: 2026-09-18  
**Decision Record**: [ADR-0001](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md), [ADR-0008](../adr/0008-step-reuse-in-regression.md)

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

### What This Document Does Not Yet Specify

This section is not the algorithm — it exists so a reader building a port from this document alone
does not discover the gap only after building the wrong thing. Three areas the existing
implementations already handle are not written down here, and a port that follows only what is
below will fail specific corpus scenarios as a result:

- **Bindable parameters and ungrounded plan steps.** This document does not specify how a schema
  registers which parameters must end up ground, the check performed when a candidate solution's
  `open` set is empty but its substitution leaves a registered parameter unbound, that such a node
  is *skipped* rather than accepted so the search continues for a groundable (possibly costlier)
  plan, or the `UngroundPlanStep` failure kind. All of that is [ADR-0005](../adr/0005-bindable-parameters-and-ungrounded-plan-steps.md)'s
  content, not this document's. A port built from this document alone returns a cheap ungrounded
  plan and fails `corpus/Soundness/unground-solution-keeps-searching.json`,
  `corpus/Failures/unground-plan-step.json`, and `corpus/Validation/unbindable-parameter.json`.
- **Two of the four schema-validation rules.** "Operator Schemas" above states bound-effects and
  flat-terms-only, but not the rule against a parameter that never appears in any precondition,
  add, or delete list (`UnusedParameter`), nor the rule against two schemas sharing the same name
  and arity (`DuplicateSchemaSignature`). A port implementing only the two rules stated above fails
  `corpus/Validation/unused-parameter.json`, `corpus/Validation/duplicate-schema-signature.json`,
  and `corpus/Validation/multi-error.json`.
- **The already-satisfied fast path.** Nothing here states that a goal already true in the initial
  state returns a plan without expanding any search node at all — zero, not one — which both corpus
  runners assert literally. A port following the pseudocode below pops at least one node and fails
  `corpus/Failures/already-satisfied.json`.

The `corpus/` scenarios named above are themselves the authoritative behavioral contract for these
three areas until a design documents them; ADR-0005 is the authority for the first. Closing this
gap is future scope, not an oversight nobody noticed — it predates this epic and is unrelated to
step reuse, which is this document's current subject.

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
- **Regress**: unify the condition with an **add-list effect** of a standardized-apart operator schema. The selected condition, *and every other open condition the instance's add list also discharges* (see Step Reuse below), is replaced in `open` by the operator's preconditions (with the unifier applied), the instantiated operator is **prepended** to the plan, and its cost added to `g`.

Every successful unification is one branch; multiple matching facts or operators are the search's choice points, managed by the A\* open list rather than explicit backtracking.

**`PlanningDiagnostics.NodesExpanded` counts nodes popped from the open list**, not nodes pushed onto it. A node that is constructed and pushed but never popped — because a cheaper node reaches a solution first, or because the search bound trips before its turn — is never counted. This is why a branch that is *reachable but never explored* (the free-match dominance case above, or a solution found before a costlier duplicate branch is popped) changes nothing observable in the corpus's node counts, and it is the rule several of the corpus's pinned node counts (and this epic's own performance gate) depend on.

A node with an empty `open` set is a solution: `plan` (with `θ` applied) is already in execution order, because regression discovers actions goal-first and prepending reverses them as it goes.

### Step Reuse: One Instance, Several Conditions

A regress move does not stop at the selected condition `c`. Once `c` unifies with add effect `e` of standardized-apart instance `o` (giving `θ′ = unify(c, e, θ)`), the planner walks every *other* remaining open condition in the canonical order (below) — carrying a substitution — and checks whether `o`'s own add list also achieves it:

For a remaining open condition `c′` and an add effect `e′` of the *same* instance `o` with `θ″ = unify(c′, e′, θ′) ≠ FAILURE`:

- if `θ″ = θ′` under [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md) walked-resolution equality — the discharge adds no new binding — discharge `c′` with **no branch**. This is free and strictly dominating over the *not-discharged* alternative for `c′`: the substitution is unchanged and the child's `open` is a subset of the not-discharged child's, so every plan reachable without the discharge stays reachable with it, at no greater cost;
- otherwise, discharging `c′` would add a binding, and that binding may be the wrong choice. The planner **forks**: one continuation discharges `c′` under `θ″`, one leaves `c′` open under `θ′`. A condition that unifies with several of `o`'s add effects under different bindings forks once per effect — **except** that two add effects producing the *same* `θ″` for the *same* `c′`, compared under [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md) walked-resolution equality (the identical test the free-match case above uses, not structural equality of the substitutions' representations), collapse to a single discharged branch rather than two identical ones. The comparison and the collapse are scoped to one remaining condition within one branch of the walk: it is not a global dedupe across conditions, and it does not merge branches that arose from different discharge choices earlier in the same walk. This collapse is purely an efficiency property — it changes how many redundant children a node produces, never which plans are reachable — and no corpus observable can detect it: `corpus/Soundness/discharge-duplicate-effects.json` exercises the guard but cannot see it, because (per "Search Space" above) `NodesExpanded` counts only nodes popped from the open list, and the duplicate branch there is a solution leaf the search never needs to pop separately. An implementation that omits this collapse entirely still passes every corpus scenario; it only does redundant work. A port author must therefore take this rule from the design, not from the corpus.

**"Free dominates, nothing else" — and why the wording matters.** The free-match dominance above is over the not-discharged alternative for that one condition `c′` only. It does **not** generalize to "a free match dominates every binding-introducing alternative," and a design (or implementation) that stops walking after the first free match reintroduces a completeness bug: consider an instance whose add list contains both `p(a)` and `p(?y)`, and whose delete list contains `d(?y)`, with an open condition `d(c)` still needed. Discharging the remaining open condition `p(?x)` via the free match `p(a)` leaves `?y` unbound, so the clobber probe `unify(d(?y), d(c))` succeeds and the branch is pruned; discharging the *same* condition via `p(?y)` binds `?y ↦ x`, and now the clobber probe `unify(d(x), d(c))` fails (assuming `x ≠ c`) and the branch survives. Treating the free match as dominant and skipping the binding fork would prune the only surviving branch — adding an add effect would then *reduce* the reachable plan set, which is incoherent for a search whose whole point is to widen reachability. Both forks are therefore always produced (`corpus/Soundness/discharge-free-and-binding-effects.json` pins this).

A second counterexample motivates the fork itself, rather than always discharging: with schema `Make(?y)` (precondition `ready(?y)`, add `p(?y)`, `q(?y)`), state `{ready(b), q(a)}`, and goal `[p(?x), q(a)]`, discharging `q(a)` unconditionally forces `?y ↦ a`, for which no fact satisfies `ready(a)` — the only plan, `Make(b)`, is lost. Keeping the not-discharged branch alongside the discharged one preserves it.

Today's (pre-discharge) search tree is a strict subset of the new one: the discharge rule can only add reachable plans, never remove one.

**Worked trace — the woodcutter recovery.** Extending the Worked Trace domain below with `hasFirewood` and `felled(?tree)` as two goal conditions on the same tree:

```plaintext
Goal: [hasFirewood, felled(tree7)]     (20 mature trees; ChopLog adds log(?tree), felled(?tree))

open {hasFirewood, felled(tree7)}
  regress MakeFirewood(?log)            adds {hasFirewood}; felled(tree7) does not unify — no discharge
open {log(?log), felled(tree7)}         plan [MakeFirewood(?log)]
  regress ChopLog(?t)   θ: {?log ↦ ?t}  adds {log(?t), felled(?t)}
    felled(tree7) unifies with felled(?t), binding ?t ↦ tree7  → FORK
    · discharged:     open {mature(tree7), hasAxe}  plan [ChopLog(tree7), MakeFirewood(tree7)]
    · not discharged: today's branch, kept (and still fails downstream, exactly as before)
  resolve mature(tree7), regress GetAxe, resolve axeAvailable
open {} → SOLUTION   GetAxe, ChopLog(tree7), MakeFirewood(tree7)   cost 7, 7 nodes expanded
```

The reversed goal `[felled(tree7), hasFirewood]` reaches the same node in the same 7 expansions, because condition selection (below) never reads the goal's order. A reused step is a single entry in `plan`, so it is charged once in `g` and once in the final reported cost — no special casing.

### The Clobber Check

Regression's classic trap: an operator chosen to achieve one condition may **delete** another condition the plan still relies on. When regressing through operator `o`, the planner checks `o`'s delete list against the conditions the resulting child still needs: `(open − selected − discharged) ∪ protected`, under the substitution that results from *every* discharge in this regress (not the pre-discharge `θ`). Two refinements follow from step reuse:

- A delete effect is never probed against a condition the *same* instance's own add list also discharges — within one action's effects the add wins (`result = (state − deletes) ∪ adds`), so a schema like `Refresh(?x)` that both adds and deletes `p(?x)` is not self-defeating.
- The substitution used for the probe is the one *after* every discharge, which is at least as bound as the pre-discharge `θ`. A more-bound substitution can only produce fewer unifications, so the check prunes strictly no more than it did before — it becomes neither less sound nor less conservative than described next.

If a delete effect **unifies** with any needed condition under that substitution, the branch is pruned; either way, the substitution the probe would have produced is discarded — the probe never touches the substitution actually threaded through the search.

Prune-on-unifiable is *sound but conservative*: it can reject a branch where the delete effect and the needed condition would ultimately bind to different objects. The complete alternative — carrying disequality constraints (`?x ≠ oak3`) through the search — is deliberately out of scope; see Completeness Boundary below and Deferred.

### Pseudocode

```plaintext
plan(s0, schemas, goal, options):
  h(n) = count of conditions in n.open not satisfiable in s0     // heuristic
  tables ← precompute needs/supplies/destroys and candidate-count buckets from s0, schemas
  open ← priority queue by f = g + h
  push(open, Node(open: goal, protected: {}, θ: {}, plan: [], g: 0))

  loop:
    if options exceeded (iterations, wall-clock):  return Failure(diagnostics)   // closestGoalSet in canonical order
    if open is empty:                              return Failure(no plan)
    n ← pop lowest f
    if n.open is empty:                            return Plan(apply(n.θ, n.plan), n.g)

    C ← selectConditions(n.open, tables, options.branchOverTiedConditions)
      // default: one winner (fewest-candidates → consumer-first → destroyers-first → canonical order);
      // with the option set: every tied-best condition, iterated in canonical order

    for c in C:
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

          // Step reuse: walk the remaining open conditions in canonical order,
          // discharging every one that o's add list also achieves (see Step Reuse above)
          for (θ'', discharged) in dischargeSets(n.open − c, o, θ'):
            if clobbers(o.delete, (n.open − c − discharged) ∪ n.protected, θ''):  continue
            if planLengthExceeded(n.plan, options.maxPlanLength):  continue       // prune, flag diagnostics
            push(open, Node(
              open:      (n.open − c − discharged) ∪ o.preconditions,
              protected: n.protected,
              θ:         θ'',
              plan:      [o] ++ n.plan,            // prepend ⇒ execution order
              g:         n.g + cost(o, θ'', s0)))
```

### Heuristic and Ordering

- **h** counts open conditions not satisfiable in the initial state. It is fast, effective for GOAP-scale problems, and the standard choice — but it is **not admissible**: because step reuse lets one operator instance discharge several open conditions in a single regress, and a raw count of conditions is not a cost, `h` can overestimate the remaining cost. Plans are therefore near-optimal rather than provably optimal. The heuristic is a pluggable strategy; hosts with stronger domain knowledge can substitute their own.
- **Condition selection** picks which open condition (or, with `BranchOverTiedConditions` set, which conditions) to regress or resolve next, in four stages, each breaking ties left by the one before:
  1. **Fewest-candidates-first**: the tied-best set is every condition whose candidate count (matching facts in the initial state plus add effects sharing its functor/arity, across all schemas) is minimal. This shrinks branching the same way most-constrained-variable ordering does in CSP solving.
  2. **Consumer-first**: among conditions still tied, prefer one whose achievers' *preconditions* share a functor/arity with another tied condition's achievers' *add effects* — regress the consumer first, so the supplier is regressed later and can discharge both in one instance. Computed from two tables built once per `Plan` call, never by unification: `needs[k]` (precondition keys of every schema whose add list contains key `k`) and `supplies[k]` (those same schemas' add keys). `score(c) = |needs[k(c)] ∩ ⋃ { supplies[k(c′)] : c′ tied, c′ ≠ c }|`; highest score wins.
  3. **Destroyers-first**: among conditions still tied on consumer score, prefer one whose achievers' *delete* keys intersect another tied condition's achievers' *precondition* keys, from a third table `destroys[k]` built in the same pass. Regressing the destroyer first makes its achiever the plan's **last** step (regression prepends), so its deletes can no longer clobber a condition the plan still needs earlier in execution order. This rule is load-bearing, not cosmetic: on a state `{s, m}` with `MakeZed` (precondition `s`, adds `zed`, deletes `m`) and `MakeAlpha` (precondition `m`, adds `alpha`), the goal `[zed, alpha]` has a cost-2 plan `MakeAlpha, MakeZed` that is unreachable if `alpha` is selected first — a deterministic tie-break lacking this rule would pick that side for *every* goal order, not merely some, losing a plan positional tie-breaking used to find.
  4. **Canonical order** (below) breaks any remaining tie.

  With `BranchOverTiedConditions` set, stage 1's whole tied-best set is expanded — one child per member, iterated in canonical order — instead of narrowing further; stages 2–3 are skipped because every tied member is explored anyway.

  **This is a discriminator, not a completeness guarantee, and not a superset of positional tie-breaking.** Where consumer score and destroy score both end in a tie, the canonical order decides, and it can decide wrongly for a goal that happened to succeed under some orderings before: on the woodcutter domain's three-condition goal `[hasFirewood, felled(tree7), hasAxe]`, all three conditions tie at one candidate, `hasFirewood` and `felled(tree7)` tie again at consumer score 1 (`ChopLog` genuinely needs `hasAxe`, which the third condition supplies), and both score 0 on destroys — the canonical order settles it, and settles it the same way regardless of which of the goal's 6 orderings a host wrote, where positional tie-breaking succeeded on 3 of the 6. `BranchOverTiedConditions` recovers this case (6 of 6), but the underlying blocker is the conservative clobber check pruning a second `ChopLog` whose fresh tree variable is merely *unifiable* with the bound `tree7` — see Completeness Boundary below. The rule's reach also has a structural limit: where the consumer/supplier relation is more than one regress deep, no tied condition's achiever directly supplies another's precondition, and the default rule cannot see it — the default returns `SearchExhausted` where `BranchOverTiedConditions` finds a plan. The design states this limit rather than claiming completeness; see [ADR-0008](../adr/0008-step-reuse-in-regression.md) for the measurements.

  Selection is a pure function of the open condition set, the initial state, and the registered schemas — never of the order a host wrote a goal's conditions in — so permuting a goal's conditions changes neither the returned plan, its cost, nor `PlanningDiagnostics.ClosestGoalSet`, which is reported in the canonical order for the same reason.
- **Candidate ordering**: the store yields matching facts in host-controllable order (e.g., nearest-first), so the first branch explored is likely the best — turning backtracking from routine into rare.

### The Canonical Condition Order

Selection and diagnostics both need a deterministic order over conditions that depends only on their structure, identical in every implementation, never on how a term happens to render as text — a rendering-based comparison would diverge, because .NET's ordinal string comparison is UTF-16 code-unit order while Rust's is Unicode code-point order, and the two disagree above the Basic Multilingual Plane (the class of divergence [ADR-0006](../adr/0006-substitution-equality-is-walked-resolution.md) and Epic 13 exist to prevent). The order:

1. functor, compared by Unicode scalar value (code point), not UTF-16 code unit;
2. arity, ascending;
3. arguments, left to right: constants before variables; two constants compare first by kind tag in the term model's own variant order (string, long, double, boolean), then by value — strings by the same code-point rule, longs numerically, doubles by numeric value with `-0.0` comparing equal to `0.0` (never by rendering, which would reimport the negative-zero divergence the double-rendering rules above deliberately settled); two variables compare by name (code-point) then by standardize-apart generation.

Two conditions that compare equal under this order are structurally identical, so their relative order is unobservable — with one .NET-only exception: a C# `string` can hold an unpaired surrogate, which scalar-value enumeration maps to U+FFFD, so two distinct such strings would otherwise compare equal. Rust's `&str` cannot represent such a string, so no input shared across ports can reach the case. .NET therefore adds an ordinal tie-break after the scalar-value comparison — inert for every string Rust can represent, and a total order for the ones it cannot. This is an idiom divergence under [ADR-0004](../adr/0004-multi-language-implementations-in-one-repository.md), not a behavioral one.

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
  maxIterations           — cap on node expansions
  timeout                 — wall-clock budget
  maxPlanLength           — cap on operators per plan (prunes runaway regressions)
  branchOverTiedConditions — expand every tied-best condition instead of one (default false)
```

Exceeding any bound is **graceful**: the planner returns a failure result carrying diagnostics (nodes expanded, deepest goal set reached — reported in the canonical condition order regardless of goal order — elapsed time, which bound tripped) rather than throwing. Cooperative cancellation takes the same exit: a host-supplied cancellation token is polled at the bound checkpoint and reports as a distinct failure kind with the same diagnostics, never as an exception ([ADR-0002](../adr/0002-bounded-search-exits-are-failure-values.md)). Unsolvable goals are discovered by search exhaustion under these same bounds — the planner has no analytic unreachability detection (accepted in ADR-0001).

`branchOverTiedConditions` is off by default because its cost is not one a host should pay unknowingly: measured on the shared corpus, turning it on takes `survival-agent` from 164 to 6,653 nodes expanded and `blocks-world-sussman` from 12 to 395. It recovers plans the default selection rule's heuristic cannot see (see "Heuristic and Ordering" above) at that cost, which the host chooses to pay per call.

## Completeness Boundary

Step reuse and reuse-aware selection recover plans the planner used to lose (see "Step Reuse" and "Heuristic and Ordering" above), but they do not make the search complete. A solvable problem can still return `SearchExhausted`, because the clobber check's conservatism (above) prunes every route to it: on the woodcutter domain, the goal `[hasFirewood, mature(tree7)]` is solvable — chopping *any* tree other than `tree7` (for instance `GetAxe, ChopLog(tree3), MakeFirewood(tree3)`) satisfies `hasFirewood` while never touching `mature(tree7)`, which already holds and needs no action — yet every `ChopLog` instance is pruned outright, because its delete effect `mature(?tree)` is merely *unifiable* with the still-unbound, protected condition `mature(tree7)` at regress time, before the search ever learns that `?tree` could bind to some other tree. Step reuse cannot help here: it recovers reuse *within* a surviving branch, and this goal has no surviving branch to reuse a step in. This case is pinned in the corpus at [`corpus/Soundness/clobber-prune-survives-step-reuse.json`](../../corpus/Soundness/clobber-prune-survives-step-reuse.json). Lifting it requires disequality constraints (`?tree ≠ tree7`) carried through the clobber probe, which is [Epic 16](../epics/16-complete-clobber-check-disequality-constraints.md)'s scope — see also the Deferred list below.

## Plan Output and Execution

A plan is a value: an ordered list of **ground operator instances** (name + bindings) with the total cost. PlanT does not execute plans — execution, replanning triggers, and movement belong to the host (see [GOAP § Integration with FSMs](../reference/goap.md#integration-with-finite-state-machines)). Two helpers support the host's execution loop:

- **simulate(state, plan)** — applies the plan's effects step by step, returning each intermediate state (debugging, UI previews).
- **validate(state, plan)** — checks the plan's preconditions still hold against a *current* state; a false result is the host's replan signal.

## Cross-Language Strategy

The conceptual model — terms, unification, store, regression — is identical across .NET, TypeScript, and Rust; APIs are idiomatic per ecosystem. Consistency is enforced by a **shared conformance corpus**: planning problems (facts, schemas, goal, options) and expected outcomes expressed as language-neutral data files, run by every implementation's test suite. A behavioral divergence between implementations is a failing test, not a documentation footnote.

## Deferred

Explicitly out of scope for v1, each requiring an ADR to introduce:

- **Planning-graph optimization layer** (deferred by ADR-0001; representation and store are unaffected if added).
- **Disequality constraints** in the clobber check (completeness over conservatism) — [Epic 16](../epics/16-complete-clobber-check-disequality-constraints.md) owns this loss and the constraint mechanism that would lift it; see Completeness Boundary above.
- **STRIPS extensions**: conditional effects, negative preconditions, numeric fluents, durative actions — extend along ADL/PDDL lines when a real use case demands it, not speculatively.
- **Multi-agent coordination** and goal arbitration/utility systems.
