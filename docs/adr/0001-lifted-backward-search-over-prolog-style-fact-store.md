# 1. A\* planning over a Prolog-style fact store

Date: 2026-07-04

## Status

Accepted. Decisions 2 and 4 are amended by [ADR-0016](0016-planning-strategies.md) (2026-12-28): the
host chooses the search for each call, and lifted backward search is one of the choices and no
longer the default. The title was "Lifted backward search over a Prolog-style fact store" until then,
and the file keeps its name so that links to it hold.

Consequences left numeric fluents out until use cases demand them.
[ADR-0021](0021-operators-can-compare-and-change-numbers.md) (2026-12-29) takes them up in part:
operators and goals compare numbers, and operators add facts with computed sums, under forward
progression only.

## Context

PlanT is a cross-language planning library (.NET, TypeScript, Rust) built around a Prolog-style fact storage engine, with per-session performance controls (timeouts, iteration caps) and GOAP-shaped use cases — single agents planning sequential actions in game engines and autonomous systems.

The central representational question is how the planner handles **objects**. Propositional GOAP (fixed boolean keys) cannot express "chop *a mature tree*" or record which tree was chopped; classic implementations push object selection into imperative procedural preconditions the planner cannot reason about. We want this declarative: the action states `mature(?tree)` as a precondition, the planner chooses the binding, and the binding flows through the plan.

That requires **lifted** operators, and there are two standard ways to integrate them into search:

1. **Grounding**: instantiate every operator against every compatible object, then plan propositionally. This is what classical GraphPlan does. Ground action count is combinatorial in objects × parameters, and the planning graph (layered expansion, mutex constraints, backward extraction) is a substantial subsystem built beside the fact store.
2. **Lifted search**: keep variables symbolic and bind them by unification when preconditions are matched against facts. This requires substitutions, binding propagation, and backtracking in the planner — but a Prolog-style fact store *already* requires exactly that unification machinery for its query engine.

GraphPlan's distinctive benefits (mutex pruning, naturally parallel plans, built-in unreachability proofs) pay off in domains with many independent concurrent actions. Our target use cases are single-actor and sequential, where those benefits are marginal while the subsystem cost is not.

Theory references: [GOAP](../reference/goap.md), [STRIPS](../reference/strips.md), [Unification](../reference/unification.md).

## Decision

PlanT's planner is a hybrid of STRIPS representation, Prolog-style storage, and GOAP-style search:

1. **STRIPS representation**: world state is a set of ground facts under the closed-world assumption; operators are schemas with parameters, preconditions, an add list, and a delete list.
2. **Lifted operators, no up-front grounding**: variables are bound at plan time via unification. A plan step is an instantiated operator (`ChopLog(oak3)`), so object choices are recorded in the plan itself. *Amended by [ADR-0016](0016-planning-strategies.md): this holds for backward regression. Forward progression may list, once per call, the ground steps that can ever apply. Operators stay lifted in the model, and object choices are still recorded in the plan.*
3. **The Prolog-style fact store is the single state and query engine**: precondition matching *is* a store query (unify against indexed facts, backtrack over candidate bindings). One unification engine serves both storage and planning.
4. **Backward (regressive) A\* search with GOAP-style per-action costs**: goals regress through operator effects via unification; A\* with a goal-condition heuristic orders the search, and numeric costs express preference between valid plans. *Amended by [ADR-0016](0016-planning-strategies.md): this is one of two directions. The default is A\* forward over states, which returns the cheapest plan.*
5. **No planning graph in the initial architecture.** GraphPlan-style expansion is explicitly deferred, treated as a possible future optimization layer. The representation and storage layers are unaffected if it is added later; doing so warrants a new ADR.

## Amendment (2026-12-25): measured reach of backward search on movement worlds

The December 2026 audit ([report](../investigations/2026-12-planner-audit/report.md)) measured two of the risks recorded below, on the Rust port.

1. **Exhaustion does not identify an unsolvable goal.** Consequences says that unsolvable goals "are discovered by search exhaustion". A solvable goal can also exhaust or run to a bound, and an unsolvable one can run to a bound. See the design's [Completeness Boundary](../designs/planner.md#completeness-boundary).
2. **The recorded risk is smaller than what was measured.** It reads "long plans in large domains may search poorly". In a world of ten facts, a goal with a four-step plan runs to the default 20,000-iteration limit. The planner solved 8 of 80 solvable goals in that world, where a robot carries things between four rooms, and 8 of 94 in a world of keys and doors. The cause is measured, not fully diagnosed.

The decision is unchanged. What to do about movement worlds is an open question. (Answered on 2026-12-28 by [ADR-0016](0016-planning-strategies.md): forward progression solves every goal of those two worlds.)

## Consequences

**Positive:**

- Maximum reuse: the unification engine required by the storage layer is also the planner's inner loop — one core mechanism to implement, test, and port across the three language ecosystems.
- Object selection is fully declarative. Preconditions like `mature(?tree)` restrict candidates, and bindings thread through the plan, eliminating the procedural-precondition escape hatch and its hidden decision-making.
- Avoids the combinatorial ground-action blowup of grounding-based approaches; the search touches only bindings it actually reaches.
- Substantially simpler than a planning-graph subsystem, keeping the cross-language conceptual model small and portable.
- Immutable fact-set states with structural sharing make backtracking cheap and thread-safety natural.

**Negative / risks:**

- The planner must implement substitutions, standardize-apart variable renaming, and backtracking over choice points — more complex than propositional GOAP, with silent-wrong-answer failure modes if done carelessly (see the Practical Considerations in the [Unification reference](../reference/unification.md)).
- Heuristics for lifted backward search are weaker than modern grounded-planning heuristics; long plans in large domains may search poorly. Mitigation: binding-ordering heuristics, and the deferred planning-graph option if profiling demands it.
- No mutex reasoning or built-in unreachability detection: unsolvable goals are discovered by search exhaustion, bounded by the per-session timeout and iteration caps the requirements already mandate.
- Pure STRIPS expressiveness limits apply (no conditional effects, no numeric fluents); if use cases demand them, extend deliberately along ADL/PDDL lines rather than ad hoc. *Amended by [ADR-0021](0021-operators-can-compare-and-change-numbers.md): operators can compare and change numbers held in facts, and only forward progression plans with them. Conditional effects stay out.*
