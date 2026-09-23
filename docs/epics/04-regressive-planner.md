# Epic 04 — Regressive Planner

> **Status**: Implemented
> **Superseded in part by**: [Epic 14 — Regression Completeness: Step Reuse](14-regression-completeness-step-reuse.md) — features Backward Plan Search, Plan Soundness Under Interference
> **Superseded in part by**: [Epic 16 — Complete Clobber Check Through Disequality Constraints](16-complete-clobber-check-disequality-constraints.md) — feature Plan Soundness Under Interference

Delivers the planner itself: lifted backward A* search that regresses goals through operator
effects via unification, bounded by per-invocation performance controls, and failing gracefully
with diagnostics when no plan is found within bounds. This is the capability the whole library
exists for. Depends on Epics 01–03.

## Features

### Feature: Backward Plan Search

Finds a sequence of operator instances that transforms the initial state into one satisfying
the goal.

- As a user, I can call the planner with an initial state, registered schemas, a goal, and
  options, and receive either a plan or a failure result
- As a user, a returned plan is a sequence of fully ground operator instances in execution
  order — object choices like `ChopLog(oak3)` are recorded in the plan itself
- As a user, when several objects could satisfy a precondition, the planner chooses a binding
  declaratively; I never write procedural precondition code to pick objects
- As a developer, executing the returned plan step by step from the initial state provably
  reaches a state satisfying the goal — every plan the planner returns is sound
- As a developer, lower-cost plans are preferred: given operators with different costs, the
  planner returns a near-optimal plan under its documented heuristic

### Feature: Plan Soundness Under Interference

Guarantees the planner never returns a plan in which one action destroys a condition another
step relies on.

- As a developer, a candidate action whose delete effects could destroy a condition the plan
  still depends on is not used to extend that plan (the clobber check)
- As a developer, this check is conservative by design: it may reject some workable plans, but
  it never admits an unsound one — completeness refinements are explicitly deferred per the
  design's Deferred list

### Feature: Search Guidance

Orders the search so that typical GOAP-scale problems solve quickly with little backtracking.

- As a user, planning on small domains (a few dozen facts and schemas) completes fast enough
  for interactive use, e.g. per-frame game AI budgets
- As a developer, the default heuristic and condition-selection strategy are documented,
  including where the default heuristic sacrifices strict optimality
- As a developer, the heuristic is a pluggable strategy: a host with domain knowledge can
  substitute its own without modifying the planner

### Feature: Performance Controls and Failure Diagnostics

Bounds every planning invocation and reports failures with enough detail to act on.

- As a user, I can cap a planning call by maximum iterations, wall-clock timeout, and maximum
  plan length, and the call respects those bounds
- As a user, exceeding a bound returns a graceful failure result — not an exception — that says
  which bound tripped
- As a user, a failure result carries diagnostics: nodes expanded, elapsed time, and the deepest
  goal set reached, so I can tell an unsolvable goal from an under-budgeted one
- As a user, an exhausted search (no plan exists within bounds) is reported distinctly from a
  tripped bound
- As a developer, multiple planner instances run concurrently without interference — no shared
  mutable state between planning sessions
