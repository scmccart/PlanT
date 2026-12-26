# 16. Planning strategies: the host chooses the search per call

Date: 2026-12-26

## Status

Proposed. If accepted, amends [ADR-0001](0001-lifted-backward-search-over-prolog-style-fact-store.md),
decisions 2 and 4.

The changes that carry this ADR out may be drafted, and applied on a branch, while it is proposed.
Its evidence can only be reproduced by code that those changes add. It is accepted in the pull
request of the change that adds forward progression, when that change meets the condition under
Consequences. No library code that departs from ADR-0001 merges before then.

## Context

ADR-0001 chose one search for every host: lifted backward A\*. It named two risks, weak estimates
and no way to detect an unreachable goal. The
[December 2026 audit](../investigations/2026-12-planner-audit/report.md) measured both. Today's
planner returns only valid plans, but on the audit's six worlds it finds a plan for 311 of 623
solvable goals, and 259 of those plans are the cheapest.

A [follow-up investigation](../investigations/2026-12-planning-strategies/report.md) then measured
repairs and alternatives in a scratch copy of the Rust port.

The forces in play:

- **No single search wins everywhere.** The measurements below show each direction losing badly on
  a kind of world the other handles in well under a millisecond.
- **The intended hosts are game AI in several genres.** The first is a real-time tactics
  autobattler: one unit, a map the host folds into a single move step, several objectives in one
  call, a budget of a few milliseconds, and the cheapest plan wanted every time.
- **Hosts want different things from a call.** Some need the cheapest plan, some need any plan
  quickly, and some need to know that no plan exists.
- **Every search is implemented three times.** Per
  [ADR-0004](0004-multi-language-implementations-in-one-repository.md), a search is a shared
  contract that each port must match.
- **Part of a seam exists already.** The estimate and the candidate ordering are host options.
- **ADR-0001's reuse argument covers forward search too.** Applying an operator to a state is a
  query against a fact store, the same query regression uses.

### What was measured

"Backward, repaired" is today's search with three changes: it revisits its choice of which
condition to work on, it uses an estimate that never overestimates, and among equally promising
nodes it takes the one nearest a solution. "Forward" searches states from the initial state with
ground steps and merges states reached by different orders. Times include forward's grounding.

| World | Backward, repaired | Forward |
|---|---|---|
| Audit's six worlds, solvable goals solved (of 623) | 478 at 2,000 nodes | 623 |
| Audit's six worlds, impossible goals proved (of 356) | 61 | 356 |
| Audit's six worlds, total time | 153 s | about 0.1 s |
| Tactics map, 100 positions, moves priced by distance, two objectives | 4.4 ms median, 123 ms worst | 7.3 ms median, 17 ms worst |
| Same map, three objectives | 28 of 35 solved, 176 ms median | 35 of 35 solved, 21 ms median, 60 ms worst |
| 300 interchangeable trees, three-part goal | 0.1 ms | 1,057 ms; about 6 ms once interchangeable objects are detected |
| Warehouse, 300 items, one easy delivery | 0.3 ms | 20 ms; 16 ms with detection |
| Warehouse, 300 items, deliver two items | reaches the 5,000-node limit | times out; 96 ms with detection |
| Tactics map, 400 positions, three objectives | times out at 5 s | times out, or reaches the node limit |

Five more results shape the decision:

- **Forward search cannot ground a parameter that no precondition binds.**
  [ADR-0005](0005-bindable-parameters-and-ungrounded-plan-steps.md) allows such a parameter when an
  add effect binds it, as in `Move(?from, ?to)`.
- **Forward grounding grows with the model.** A folded map has a move for every pair of
  positions: 10,000 steps and 6 ms at 100 positions, 160,000 steps and 120 ms at 400.
- **Interchangeable objects can be detected.** Objects that no operator or goal names, and that
  can be swapped without changing the initial facts, need only one representative per situation.
  With that, forward's work stops growing with the number of such objects; only its setup grows.
  A host cost function can tell objects apart in a way no fact shows: before objects that reach one
  were kept distinct, three tactics goals came back one unit costlier. With that rule, no answer
  changed across 2,084 results.
- **Steps that cannot contribute to the goal can be dropped.** Forty irrelevant pick-ups took
  forward's worst three-objective time from 60 ms to 458 ms, and dropping such steps brought it
  back, with every cheapest cost unchanged.
- **One backward search of 20,000 expansions held more than a gigabyte.**

Every cheapest cost was confirmed three ways: by forward search with no estimate, by the audit's
exhaustive oracle, and by the backward result.

These numbers come from a spike on one machine, in one port, on the audit's worlds and on generated
ones. The investigation folder holds the worlds, the raw results and what is needed to rebuild the
spike. No test in this repository reproduces them yet.

### The alternatives considered

1. **One backward search, repaired.** The smallest change. It leaves half the movement goals
   unsolved, cannot prove a goal impossible, and prices a step before it knows the step's
   arguments.
2. **Replace backward search with forward search.** Wins on every small world, and with detection
   it no longer collapses on interchangeable objects. It still rejects operators that ADR-0005
   allows, and it pays a setup cost that backward search does not: an easy goal in a 300-item
   store costs it 16 ms against 0.3 ms.
3. **Run both and return the first answer.** Not measured. It doubles the work of every call and
   makes time and memory limits harder to state.
4. **Let the planner pick by inspecting the world.** Not measured. A wrong guess would be invisible
   to the host.
5. **A strategy the host chooses per call.**

## Decision

We will make the search a strategy that the host chooses for each planning call.

1. **A strategy is a value in the planner options.** It names a search direction, an estimate, and
   a queue order. Each port offers the same built-in strategies under the same names.
2. **There are two directions.** Backward regression is ADR-0001's search and stays lifted.
   Forward progression searches states from the initial state by applying ground steps, and treats
   two routes to the same state as one node.
3. **Forward progression may ground.** Once per call, it may instantiate the steps that can ever
   apply, found by reachability from the initial state with deletes ignored. This amends ADR-0001
   decision 2, which stays in force for backward regression. Decision 4 now describes one of two
   directions, and no longer the default one.
4. **Forward progression may skip work that cannot matter.** It may drop steps that cannot
   contribute to the goal, and it may let one object stand for others it has shown to be
   interchangeable. Neither may change the cost of the cheapest plan. An object that reaches a
   host-computed cost is never treated as interchangeable.
5. **Soundness is not a strategy property.** Every strategy returns only plans that validate, in
   the same plan and failure types, under the same limits
   ([ADR-0002](0002-bounded-search-exits-are-failure-values.md)).
6. **Each strategy declares three guarantees.** Whether a returned plan is the cheapest. Whether it
   finds a plan whenever one exists, given enough limits. Whether exhausting the search proves that
   no plan exists. The guarantees are documented and tested per strategy.
7. **The estimate is an axis of its own.** An estimate that never overestimates keeps the cheapest
   plan guarantee; one that may overestimate trades it for speed. A built-in estimate may compute
   reachability with deletes ignored. That is not the planning graph ADR-0001 deferred, which stays
   deferred.
8. **The host chooses; the planner does not guess.** There is no automatic selection and no
   combined run in this decision. The modelling guide says which strategy suits which type of
   world.
9. **The default is forward progression with an estimate that never overestimates.** A host that
   names no strategy gets the search that solved every goal on the small worlds, and the cheapest
   plan. When the default cannot handle a model, the failure of the next item tells the host to
   name backward regression.
10. **A strategy that cannot handle a model says so before it searches.** Forward progression
    returns a failure value naming the operator when a parameter is bound by no precondition.
11. **Strategies are judged by the yardstick.** It reports, per world type and strategy, the goals
    solved, the plans that are cheapest, the impossible goals reported as exhausted beside the
    solvable goals reported so, and the cost of the search in nodes. A strategy's declared
    guarantees and the guide's advice must agree with those numbers. The yardstick records no
    time. Time and memory are measured by benchmarks.
12. **A strategy gives the same result on every run.** For the same model, goal, options and
    limits, a strategy returns the same plan or the same failure, with the same node counts, on
    every run and in every port. The spike's forward search did not: its expansion counts changed
    between runs of one binary (the investigation's
    [README](../investigations/2026-12-planning-strategies/README.md), under "Rebuilding the
    harness"). Forward progression therefore fixes the order in which it takes states and steps.

Not decided here: numeric facts, the cost function's contract, and search observer events for
forward progression. Declarations by the modeller that let a strategy prune are
[ADR-0017](0017-trusted-model-declarations.md).

## Consequences

- A host can match the search to its world. At 100 positions the tactics autobattler gets the
  cheapest plan for three objectives in 21 ms median and 60 ms worst, where no backward variant
  solved every goal.
- A host can learn that a goal is impossible, where the world is small enough for forward
  progression to exhaust it.
- Backward regression remains the cheaper search where setup dominates, such as an easy goal in a
  large store, and the only search for an operator with a parameter that no precondition binds.
  Its lead on many similar objects shrinks to that setup cost once forward progression detects
  them.
- Each port gains a second search, and the shared contract grows with it. Corpus cases must name a
  strategy, and node counts are pinned per strategy.
- Changing the default changes what every host gets without asking. A call that names no strategy
  runs a different search, with different node counts, time and memory, and a model with a
  parameter that no precondition binds now fails until its host names backward regression. No
  release has consumers yet, so this costs nothing now.
- PlanT is no longer described as a backward planner. ADR-0001's title, the README and the planner
  design state the old identity and are updated by the change that adds forward progression.
- [ADR-0008](0008-step-reuse-in-regression.md) and
  [ADR-0009](0009-complete-clobber-check-through-nogoods.md) describe backward regression only.
  [ADR-0014](0014-search-observer-reports-the-real-search.md)'s events use its vocabulary, so
  forward progression reports no events until its own are defined. Until then the planner
  visualizer ([ADR-0015](0015-visualizer-is-an-unpublished-tool-over-the-typescript-port.md)) must
  name backward regression to show a search.
- A host can choose badly. The cost of a wrong choice is a slow call or a tripped limit, never an
  invalid plan. The guide and the yardstick are the mitigation.
- ADR-0001's warning about grounding now has numbers. A model with many positions or many objects
  pays for forward progression before the search starts.
- Very large folded maps are served by neither direction for more than two objectives. That needs
  a different estimate or a model that lists fewer positions, and is left open.
- This ADR rests on a spike. Before it is accepted, the yardstick must reproduce the first two
  rows of the table above from this repository, with each strategy measured as a configuration
  under the yardstick's own bounds. Those bounds are not the spike's 2,000 nodes, so the backward
  counts are restated then. Forward's 623 and 356 must hold.
- The yardstick cannot reproduce the other rows. It records no time, and its reference answers
  come from an exhaustive search that cannot cover the worlds with hundreds of like objects or the
  400-position map, and cannot price a move through the host. Those rows are reproduced by
  benchmarks, in at least one port.

The decision is carried out by separate changes: a forward progression strategy, a rewrite of the
drafted `revisit-condition-selection` change, a change for the estimate and queue order, and
amendments to the drafted `solve-rate-yardstick` and `modelling-guide-by-world-type` changes.
