# Concepts

This page is the modeling mental model: what you need to represent a domain and read a plan back,
without reading planner source. It is deliberately implementation-light — the full mechanics
(unification algorithm, the search's move types, the clobber check) live in
[`docs/designs/planner.md`](../designs/planner.md) and the theory references below; this page
only covers what you need to *model*.

## Facts and the closed world

A **fact** is a piece of ground (variable-free) truth: `axeAvailable`, `mature(oak3)`,
`at(agent, camp)`. Facts are **flat** — arguments are constants, never nested facts — which is why
PlanT never needs an occurs check (see
[Unification § Practical Considerations](../reference/unification.md#practical-considerations)).

A **state** is an immutable set of facts. PlanT assumes the **closed-world assumption**: a fact
that isn't in the state is false, not unknown. There is no explicit `NOT axeAvailable` — you show
its absence by leaving it out. This is standard STRIPS representation; see
[STRIPS § The Closed-World Assumption](../reference/strips.md#the-closed-world-assumption) for the
full argument for why that's the right tradeoff for planning-sized domains.

States never mutate. Applying an operator's effects produces a *new* state:

```text
result = (state − deleteList) ∪ addList
```

This is why simulating a plan (see [Tutorial 05](tutorials/05-execution-loop.md)) is cheap and
side-effect-free — it never touches the state you started from.

## Operators: preconditions, add lists, delete lists

An **operator schema** is a parameterized action: a name, parameters (logic variables), a list of
preconditions that must hold before it can run, an add list of facts it makes true, and a delete
list of facts it makes false. `ChopLog(?tree)` from the quick-start:

```text
Operator: ChopLog(?tree)
  Preconditions: mature(?tree), hasAxe
  Add:           log(?tree)
  Delete:        mature(?tree)
```

Parameters are `?variable` placeholders — the schema describes a *family* of actions (chop
`oak3`, chop `birch7`, …), and the planner decides which concrete object each variable binds to
during search. This lifted (parameterized) representation, rather than enumerating every ground
action up front, is what makes PlanT scale to domains with many objects; see
[GOAP § Variables and Lifted Planning](../reference/goap.md#variables-and-lifted-planning) for why
that matters in practice.

Every effect variable must also appear in the schema's parameters or preconditions — an add-list
variable that appears from nowhere would be unbound at execution time, so `SchemaSet.Create`
rejects it at registration, before any plan is ever built.

## Unification: the binding mechanism

**Unification** is how a variable becomes a concrete value. Matching the precondition
`mature(?tree)` against the fact `mature(oak3)` binds `?tree ↦ oak3`; matching it against
`mature(birch7)` binds `?tree ↦ birch7` instead — two different possible bindings, explored as two
different search branches. This is exactly the same operation the fact store uses internally to
answer a query, and the same operation the planner uses to match a goal against an operator's add
list. One engine, one algorithm, three uses — see
[Unification § Unification in Planning](../reference/unification.md#unification-in-planning) for
the full treatment, including how bindings propagate and how choice points are managed.

Every time an operator schema is used in a plan, its variables are **standardized apart** —
renamed with a fresh suffix — so two uses of `ChopLog` in the same plan (chopping two different
trees) never cross-contaminate each other's bindings.

## Why search backward

PlanT searches **backward from the goal**, not forward from the initial state. Instead of asking
"what can I do from here?", it asks "what would make the goal true, and what would make *that*
true, and so on, until I reach facts already in the initial state." This is called regression, and
it's the search strategy this library commits to (see
[ADR-0001](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md)).

Concretely: to achieve `hasFirewood`, the planner finds an operator whose add list contains
`hasFirewood` (`MakeFirewood`), replaces the goal with *that operator's preconditions*
(`log(?log)`), and repeats — regressing further back through `ChopLog`, then resolving
`mature(?tree)` and `hasAxe` directly against the initial state. The plan is built goal-first and
prepended as it goes, so by the time the open conditions are all satisfied, the accumulated plan
is already in execution order. The full worked trace, move-by-move, is in
[`docs/designs/planner.md` § The Planning Algorithm](../designs/planner.md#the-planning-algorithm).

## Goals as existential conjunctions

A **goal** is a conjunction of facts, optionally with variables — read *existentially*. `Goal.Of(new
Fact("hasFirewood"))` means "make `hasFirewood` true"; a goal like `log(?any) ∧ at(agent, camp)`
means "some log exists, and the agent is at camp" — any binding of `?any` that makes both true is
acceptable. PlanT decides *how* to reach a goal; deciding *which* goal to pursue at all is a host
concern (standard GOAP layering — see
[GOAP § Goals](../reference/goap.md#goals)).

## Two practical gotchas

Two behaviors surprise new modelers enough to call out explicitly here, rather than let you
discover them mid-project.

**A surprising `SearchExhausted`.** Before assuming a multi-condition goal is unreachable, know
what the planner already does for you, and what can still stop it. The planner reuses a step when
one action's effects achieve several of your goal's conditions at once — chopping one log can
satisfy both "have firewood" and "that tree is felled" in a single `ChopLog` — and the order you
write your goal's conditions in never changes the returned plan, its cost, or the diagnostics you
get back. The clobber check no longer exhausts a goal merely because a delete effect shares a
predicate with a needed condition: it prunes a branch only when the two are forced to be the same
fact, and otherwise lets the branch survive under a constraint (see
[`docs/designs/planner.md` § The Clobber Check](../designs/planner.md#the-clobber-check)) — which
also means a branch can be searched deeper than the old conservative check would have let it go. On
a domain where operators can regress without bound, set a `Timeout` or `MaxPlanLength` rather than
relying on `MaxIterations` alone. If a
goal still comes back `SearchExhausted` (or, for the first cause below, `UngroundPlanStep`) with no
length-bound pruning, there are three remaining causes, all explained in full in
[`docs/designs/planner.md` § Completeness Boundary](../designs/planner.md#completeness-boundary):

- **Unground solutions.** The only plan the search finds leaves a parameter unbound, and the
  planner does not choose a constant for it — it skips that solution and keeps looking for a
  groundable one. `branchOverTiedConditions` does not help: this is not a selection problem.
  You'll see `UngroundPlanStep` rather than `SearchExhausted` if no groundable plan exists at all
  ([`corpus/Failures/unground-plan-step.json`](../../corpus/Failures/unground-plan-step.json)), or a
  costlier but ground plan if one does
  ([`corpus/Soundness/unground-solution-keeps-searching.json`](../../corpus/Soundness/unground-solution-keeps-searching.json)).
- **Tied-selection reach.** Which condition the planner regresses first among several equally good
  candidates is decided by a heuristic (consumer-first, then destroyers-first, then a fixed
  structural order — see
  [`docs/designs/planner.md` § Heuristic and Ordering](../designs/planner.md#heuristic-and-ordering)).
  It is a heuristic, not a guarantee: where the opportunity to reuse a step is more than one
  regression deep, the default rule cannot see it and reports `SearchExhausted`
  ([`corpus/Domains/reuse-beyond-selection-default.json`](../../corpus/Domains/reuse-beyond-selection-default.json)).
  Setting `PlannerOptions.BranchOverTiedConditions` (`branchOverTiedConditions` in the corpus)
  widens the search to recover such cases
  ([`corpus/Domains/reuse-beyond-selection-branching.json`](../../corpus/Domains/reuse-beyond-selection-branching.json)),
  at a real cost you should know before flipping it on for every call: measured on the shared
  corpus, it takes the `survival-agent` domain from 164 to 6,653 nodes expanded and
  `blocks-world-sussman` from 17 to 730. It can also be the difference between a plan and its
  cheaper twin rather than between a plan and none: the woodcutter three-condition goal returns a
  cost-13 plan by default and a cost-7 plan under branching
  ([`corpus/Domains/woodcutter-three-condition-default.json`](../../corpus/Domains/woodcutter-three-condition-default.json),
  [`-branching`](../../corpus/Domains/woodcutter-three-condition-branching.json)). Prefer trying it
  per call on a goal that exhausted, not as a default.
- **Selection commitment.** Selecting a condition makes its achiever the *last* step of the plan.
  If the condition with the fewest candidates has an achiever that deletes another goal condition,
  that delete is forced to equal the goal condition, so the clobber check correctly prunes the only
  route through it — and the plan that achieves the other condition last, which would have been
  sound, is never generated. `branchOverTiedConditions` does not help here, because the conditions
  were never tied on candidate count in the first place; only removing the achiever that made one
  condition uniquely cheapest would. This case predates the clobber check's fix — it was previously
  masked because the conservative check exhausted the same goal for the wrong reason
  ([`corpus/Soundness/selection-commitment-boundary.json`](../../corpus/Soundness/selection-commitment-boundary.json)).

**Unordered default enumeration.** When more than one fact can satisfy a precondition (two mature
trees, for instance), the store's default candidate enumeration does not promise a stable order
across runs. If your domain has more than one equally-valid branch and you need deterministic
output — for tests, for reproducible traces, for a UI — supply `PlannerOptions.CandidateOrdering`
per call, or `State.WithDefaultOrdering` to pin it for every plan built from that state. See
[Tutorial 03: Candidate Ordering](tutorials/03-candidate-ordering.md) for a worked example.

## Where to go next

- [Quick Start](quick-start.md) — if you haven't run a plan yet, start there.
- [Tutorial 01: First Plan](tutorials/01-first-plan.md) through
  [05: The Execution Loop](tutorials/05-execution-loop.md) — the tutorial progression, each backed
  by runnable code.
- [`docs/designs/planner.md`](../designs/planner.md) — the authoritative design, for the full
  algorithm and every design decision behind it.
- [`docs/reference/`](../reference/) — implementation-agnostic theory: [GOAP](../reference/goap.md),
  [STRIPS](../reference/strips.md), [Unification](../reference/unification.md).
