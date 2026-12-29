# 16. Planning strategies: the host chooses the search per call

Date: 2026-12-26

## Status

Accepted 2026-12-28. Amends [ADR-0001](0001-lifted-backward-search-over-prolog-style-fact-store.md),
decisions 2 and 4.

Decision 3 is amended by [ADR-0021](0021-operators-can-compare-and-change-numbers.md) (2026-12-29): in
a model whose operators compute numbers, forward progression finds its steps as it needs them and does
not list them once before the search, because there may be no last one. ADR-0021 has the argument for
those models. For every other model this ADR and its argument stand unchanged.

It was proposed on the evidence of a spike, and accepted with the `forward-progression` change, once
the solve-rate measurement reproduced that evidence from this repository. See
[The figures, reproduced](#the-figures-reproduced-2026-12-28).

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

## The argument for the forward guarantees (2026-12-28)

The algorithm is in the planner design under
[Forward Progression](../designs/planner.md#forward-progression). This section argues the three
guarantees claimed there for `forward`, and the last two for `forwardFast`.

Let `s0` be the start state, `G` the goal, and `L` the value of `maxPlanLength`, or infinity. A
*plan* is a sequence of ground steps, each applicable where it stands, that starts at `s0` and ends
in a state that satisfies `G`. A *completion* of `s` is the same thing starting at `s`.

> **Claim.** Suppose no limit, timeout or cancellation stops the call, and the model is not refused.
> Under both strategies the call ends, and it returns a plan of at most `L` steps if there is one and
> `SearchExhausted` if there is none. Under `forward`, in exact arithmetic, that plan costs least
> among the plans of at most `L` steps.

**What it relies on.** Matching finds every binding under which a step's preconditions are facts of
a given set. A cost function gives one answer for the same arguments and start state. Costs are
finite and not negative.

**1. Reached facts and steps are enough.** By induction along any sequence of steps from `s0`, every
fact of every state is reached, and every step taken is one of the reached steps: ignoring deletes
only adds facts. Every variable of a step is bound by its preconditions, because a model with a
parameter that no precondition binds is refused, and an effect variable must be a parameter or occur
in a precondition (the bound-effects rule of `SchemaSet`). So a goal condition that matches no reached fact holds in no state, and rejecting
early is right.

**2. Dropped steps are not needed.** Let `π` be a completion of `s`, and take out every step that was
not kept. Run both sequences. At corresponding points, every wanted fact of the first state is in
the second. It holds at the start. A dropped step adds no wanted fact, and leaving out its deletes
removes nothing. A kept step applies in the second state, because its preconditions are wanted, and
then removes and adds the same facts in both. In the last state the facts that satisfy `G` are
wanted. So the shorter sequence is a completion, of kept steps only, no longer and no dearer.

**3. A dead end has no completion.** If `s` has a completion, by 2 it has one of kept steps. Ignoring
deletes, the same steps reach the facts that satisfy `G`, so the estimate can be reached.

**4. The estimate of `forward`.** Write `h(s)` for the value of the estimate and `price(p, s)` for the
price of a fact, which is that of the cheapest finite chain of steps from facts of `s`. Let kept step `o` lead from `s` to `s′`. Then `price(p, s) ≤ cost(o) + price(p, s′)` for
every fact `p`. If `p` is in `s′`, either it is in `s` and costs 0, or `o` adds it and it costs at
most `cost(o)`, since the preconditions of `o` hold in `s`. Otherwise use induction along the
cheapest way to reach `p` from `s′`: the dearest precondition, each at most `cost(o)` more, is at most
`cost(o)` more. The same step from facts to the goal gives `h(s) ≤ cost(o) + h(s′)`. In a goal state
`h` is 0, so `h(s)` is at most the cost of any completion of kept steps, and by 2 of any completion.

So the value a node inherits, `max(0, h(s) − cost(o))`, is at most `h(s′)`. The larger of the two is
therefore `h(s′)`, and a settled node carries exactly `h` of its state.

**5. A skipped step has a copy that is tried.** Let `m` and `m′` be alike and `τ` the renaming that
swaps them. `τ` leaves `s0`, every operator and `G` as they are. So it maps the reached facts, the
reached steps, the wanted facts, the kept steps, the changeable facts and the fixed facts each onto
themselves. It keeps the cost of a kept step: the operator is the same, and if its cost is computed,
no parameter of the step has the value `m` or `m′`, so the function is asked the same question. So `s` and `τ(s)` have completions of the same lengths and
costs, step by step renamed.

Now let `s` be a state in which a step `o` is skipped. It names one group member, `m′`, and some
earlier member of the group has the same situation in `s`. Let `m` be the earliest such member. No
changeable fact of `s` names both `m` and `m′`: the situation of `m` would then hold a fact with `m′`
written out, and the situation of `m′` holds none, because there `m′` is always the blank. So putting
`m` for the blanks in the situation of `m′` gives exactly the changeable facts of `s` that name `m`, and
the other way round. A changeable fact that names neither is not moved. The fixed facts of `s` are the
fixed facts of `s0`, and `τ` maps them onto themselves. So `τ(s) = s`. Then `τ(o)` applies in `s`, is
kept, costs the same, and leads to `τ(s′)` where `o` leads to `s′`. It names exactly one group member,
`m`, which no earlier member matches, so it is not skipped.

**6. The call ends.** There are finitely many states. A route that returns to a state it has already
passed is neither cheaper nor shorter than the known one, so it is not recorded. So every recorded
route passes each state at most once, there are finitely many of them, and each is pushed once and
put back at most once.

**7. A plan is found, and exhaustion is proof.** Of costs and the estimate this part
uses only 3 and 6, so it holds for both strategies. It also holds in rounded and capped arithmetic,
where adding a cost never lowers a total, and where 3 holds because "cannot be reached" is not a
number. Suppose a plan of at most
`L` steps exists. For a known route to `s` of length `l`, let `j` be the fewest steps of a completion
of `s` that has at most `L − l` steps, if there is one, and call the route *live* then. The route of
`s0` is live. Call a route *current* when no other known route beats it. A live route that is beaten
is beaten by a current one to the same state that is no longer (with `L` infinite, length does not
matter), so that one is live with a `j` no larger.

Suppose the queue is empty. Take a current live route with the least `j`. Its node was pushed and has
been popped, and it was not dropped as beaten. By 3 it was not a dead end. If `j = 0` the state
satisfies `G` and the call returned a plan. Otherwise `l < L`, and the node was expanded. By 2 the
fewest steps can be had with kept steps only; let `o` be the first of them. By 5 either `o` or its copy
was tried, and the state it leads to has a completion of `j − 1` steps. So that state has a known route
of length at most `l + 1`: the new one, or one that was as good. Some current route to it is live with
at most `j − 1`. That contradicts the choice. So the queue is not empty while no plan has been
returned, and by 6 the call ends, so it returns a plan.

If no plan exists the call returns none, because every route is a real sequence of applicable steps
and a returned one ends in a goal state within `L` steps. That is also why every returned plan is
valid.

**8. `forward` returns a cheapest plan.** Let `C` be the least cost of a plan of at most `L` steps. For
a known route to `s` with cost `g` and length `l`, let `d` be the least cost of a completion of `s` with
at most `L − l` steps. Then `g + d ≥ C` always, because the route and the completion together are a
plan. Call the route *best* when `g + d = C`, and give it as `j` the fewest steps of a completion that
has cost `d`. A best route that is beaten is beaten by a best one with a `j` no larger, since the
beating route has no larger `g` and no larger `d`, and the sum cannot be below `C`. The argument of 7,
with "best" for "live", shows that until a plan is returned the queue holds the node of a current
best route: the first step of the completion keeps the sum at `C`, and so does a route that is as good.

Suppose a goal state is returned with cost `g`. It was popped settled, with estimate 0. At that moment
the queue held a node of a best route, or this node is one. That node's `h` is at most `h` of its
state, so at most `d`, and its `g + h` is at most `C`. The popped node is first in queue order, so
`g ≤ C`. ∎

**No state is expanded twice under `forward` without `maxPlanLength`.** Let `s` be expanded with cost
`g`, and suppose a route of cost `g′ < g` to `s` is recorded later. That route does not pass `s`
earlier, since it would then be no cheaper than the known one. When `s` was popped, the queue held the
last node of that route created so far, whose remaining steps to `s` cost `r`. By 4 its `h` is at most `r + h(s)`, so its
`g + h` is at most `g′ + h(s) < g + h(s)`, and it would have been popped first.

**Rounding.** Totals are sums of doubles, and a sum that passes the largest double is the largest
double. With whole-number costs whose totals stay below 2^53 the arithmetic is exact. With others,
"cheapest" holds up to the rounding of the totals, as long as no sum reaches the cap; plans whose
totals do are not told apart. A state can be expanded again when rounding makes a later route look
cheaper. Part 7 does not depend on any of this.

### Review

The argument and the design text were reviewed on 2026-12-28 by the `logician` agent, separately from
their author, in two rounds. The first **accepted them with corrections**; the second **accepted** the
corrected text. The corrections are made above and in the planner design:

- Two statements about rounding were false, each with a counterexample. The text did not say what a sum
  past the largest double is, and exactness needs *totals* below 2^53, not costs.
- A rule that left a group of interchangeable objects alone, in a state where a changeable fact names
  two of its members, was not needed. Such members never have equal situations. The rule is gone.
- Six places could be read two ways, so that ports would disagree on a node count, fail, or return a
  wrong plan. Each now has one reading.

The reviewer wrote the planner from the design text and compared it with a separate exhaustive forward
search, under both strategies, on random worlds of two to five constants:

- First round: 652,040 worlds with whole, decimal and very large costs. No plan was missed,
  invalid or too long, no goal with a plan was called impossible, and with whole costs `forward` always
  returned the least cost.
- Second round, on the corrected text: 525,756 worlds and no failure. Steps were skipped in 126,989 of
  them, and in 4,678 of those a `maxPlanLength` also made the cheapest plan dearer. The least cost was
  not checked where costs reach the largest double, because totals at the cap tie.
- Broken variants were caught, among them one cost per state under `maxPlanLength`, constants that reach
  a cost function treated as interchangeable, and a sum for the estimate of `forward`. Some mistakes
  change node counts and never an answer, so only pinned counts in the corpus can catch them.

The worlds are tiny, so the runs support the argument and do not replace it. The limits, diagnostics,
cancellation and the refusal of a model were read and not run.

## Consequences

- A host can match the search to its world. At 100 positions the tactics autobattler gets the
  cheapest plan for three objectives in 21 ms median and 60 ms worst, where no backward variant
  solved every goal.
- A host can learn that a goal is impossible, where the world is small enough for forward
  progression to exhaust it.
- Backward regression remains the cheaper search where setup dominates and its own search stays
  small, as in the forest of trees, and the only search for an operator with a parameter that no precondition binds.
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
- The figures under "What was measured" come from a spike. The condition for accepting this ADR was
  that the yardstick reproduce the first two rows from this repository, with each strategy measured
  as a configuration under the yardstick's own bounds, and that forward's 623 and 356 hold. The
  next section has the result.
- The yardstick cannot reproduce the other rows. It records no time, and its reference answers
  come from an exhaustive search that cannot cover the worlds with hundreds of like objects or the
  400-position map, and cannot price a move through the host. Those rows are reproduced by
  benchmarks, in at least one port.

### The figures, reproduced (2026-12-28)

All three ports ran the solve-rate fixture and wrote the same summary, field for field. The bounds
are the fixture's, 500 expansions and 100,000 created nodes a call. The spike's bounds were
different, so the backward figures are not those of the first table. This is also the backward search
as it is, without the estimate and queue order of "Backward, repaired".

| Audit's six worlds | `backward` | `forward` | `forwardFast` |
|---|---|---|---|
| Solvable goals solved (of 623) | 388 | 623 | 623 |
| Impossible goals proved (of 356) | 56 | 356 | 356 |

Every plan of `forward` cost the least possible. Each port's test suite now fails when `forward`
loses one of these goals, returns a dearer plan, or reports a solvable goal as exhausted.

The other rows of the first table are timed by the Rust port's `strategies` benchmark, on the
investigation's own worlds. One of them does not carry over. The first table has the easy delivery in
a warehouse of 300 items at 0.3 ms for backward, and that is "Backward, repaired". The backward search
as it is takes far longer than forward there, so that row is no reason to name `backward` today.

The decision is carried out by separate changes: a forward progression strategy, a rewrite of the
drafted `revisit-condition-selection` change, a change for the estimate and queue order, and
amendments to the drafted `solve-rate-yardstick` and `modelling-guide-by-world-type` changes.
