# 18. Search changes are judged on a shared solve-rate measurement

Date: 2026-12-26

## Status

Accepted. Relies on
[ADR-0001](0001-lifted-backward-search-over-prolog-style-fact-store.md) (the search it measures),
[ADR-0002](0002-bounded-search-exits-are-failure-values.md) (a tripped bound is a failure value
with its kind, which is what the measurement counts),
[ADR-0004](0004-multi-language-implementations-in-one-repository.md) (one behaviour across ports,
shared inputs at the root),
[ADR-0005](0005-bindable-parameters-and-ungrounded-plan-steps.md) (why a ground search cannot judge
a parameter that no precondition binds), and
[ADR-0011](0011-plant-language-is-a-shared-contract.md) (the `.plant` format the worlds are written
in). It supersedes none.

It does not rely on [ADR-0016](0016-planning-strategies.md) or
[ADR-0017](0017-trusted-model-declarations.md). Both were proposed and not accepted when this
record was written.

## Context

Nothing in the repository measures how many reachable goals the planner finds. The scenario corpus
pins single cases, so it can say that one example still works. It cannot say whether a change to
the search helped or hurt overall. Every change to the condition-selection rule so far was
justified by one named failing example
([history](../investigations/2026-12-planner-audit/history.md)).

The [December 2026 audit](../investigations/2026-12-planner-audit/report.md) built a yardstick to
find out. It wrote six small worlds, planned every goal of one to three conditions from a pool, and
compared each result with an exhaustive forward search. On the Rust port, under its own limits, the
planner found 311 of 623 solvable goals. A
[second measurement](../investigations/2026-12-planner-audit/modelling.md) wrote one problem four
ways: the direct way found 8 of 80 solvable goals, and another way found 62 of the same 80. A
[third](../investigations/2026-12-planning-strategies/report.md) compared several searches on the
same worlds, and ADR-0016 proposes that searches be judged by this yardstick.

That yardstick lives in a scratch harness outside the repository. The `solve-rate-yardstick` change
brings it in.

The forces in play:

- **One example is not a measure.** A rule tuned to one failing case can lose others, and nothing
  shows it.
- **A recorded result must repeat.** The audit's runs used a wall-clock timeout, so some outcomes
  were decided by the clock. Per ADR-0004 every port must give the same result, on every run.
- **The reference answers must not come from the planner they judge.** An exhaustive forward
  search gives them, and it can do so only because the worlds are tiny.
- **ADR-0001 chose one search and deferred the rest.** A forward search in the repository needs a
  recorded line between itself and that decision.
- **How a problem is written can matter more than the search.** A solve rate that mixes kinds of
  problem, or ways of writing one, hides that.
- **Plans are near-optimal, not cheapest.** The design promises no least cost
  ([`planner.md`](../designs/planner.md), "Heuristic and Ordering"), so no check may demand one.

The alternatives considered:

1. **Keep judging search changes by named corpus cases.** No new machinery, and no way to see what
   a change lost.
2. **The exhaustive search in one port's tests, or in every port.** In one port, a test suite would
   write into the shared fixtures and the other ports would have reason to grow their own. In every
   port, three searches would have to agree, for no more information than one checked by three
   planners.
3. **A standalone script with its own `.plant` reader.** Independent of every port, but a fourth
   reader of the language outside the conformance suite, which ADR-0011 exists to prevent.
4. **A separate job or an opt-in switch for the measurement.** Cheaper test runs, and a
   measurement that a contributor can forget.
5. **Wait for ADR-0016 and build the measurement with the first strategy.** That change would then
   alter the yardstick and be judged on it in one step.

## Decision

We will keep a solve-rate measurement in the repository, as the shared fixture
`fixtures/solve-rate/`, and judge changes to the search on it.

1. **A change to the search is judged on the solve rate, beside the corpus.** The fixture holds
   hand-written worlds, a reference answer for every goal of one to three pool conditions, and a
   baseline of the goals the planner solves. Every port's normal test run plans every goal and
   compares with the same baseline. A change to the search reports its baseline diff, even when
   there is none.
2. **The reference answers come from an oracle that is a tool, not a planner.** It is an exhaustive
   forward search of a world's reachable ground states, in `tools/solve-rate/`. It never calls the
   planner. No library contains it or depends on it, and it is never published.
3. **Forward search in a library needs its own ADR.** It is a departure from ADR-0001.
   [ADR-0016](0016-planning-strategies.md) proposes it. Its status is Proposed, so it is not
   accepted. The oracle stays a tool whichever way that goes.
4. **Measurement bounds are counts, never the clock.** Every planning call runs under a recorded
   iteration limit and a recorded created-node limit, with no timeout and no cancellation. An
   outcome is then the same in every run and every port.
5. **A gained goal fails the run as a lost one does.** A newly solved goal fails every port's run
   until the baseline lists it, in the same change. The boundary moves where a reviewer can see it.
6. **Results are read by type of problem.** Each world belongs to one type, named for what makes it
   hard for the search. Counts are given for each type, and not only in total.
7. **Modelling advice is judged the same way as a search change.** One problem may be held in
   several models: the same situation and the same questions, written different ways. Two models
   are compared on the goals they share. A model that changes which goals are possible is rejected.
8. **A way of calling the planner is judged as a named configuration.** A configuration is a name
   and the planner options it sets. Every configuration plans under the same bounds. Each is judged
   on four figures: goals solved, plans at the least cost, impossible goals reported exhausted
   beside solvable goals reported exhausted, and node counts on the goals every configuration
   solved. The fixture starts with one configuration, `default`, which sets no option.
9. **This records a mechanism, not a decision about strategies.** Whether the planner gets planning
   strategies is ADR-0016's question. If it does, a strategy is measured as one more configuration.

The file shapes and the rules for worlds are in
[`fixtures/solve-rate/README.md`](../../fixtures/solve-rate/README.md).

## Consequences

- A search change can no longer land on one example. Its proposal states what it gained and lost
  for each type, and names every goal it lost.
- All three ports compare with one baseline, so they must solve the same goals. A port that solves
  a different set fails on its own, with no cross-language test.
- The oracle shares the TypeScript loader and fact store with one of the planners it judges. The
  guard is that three planners check it from their side: a valid plan for a goal the reference
  calls impossible, or a valid plan cheaper than the reference's least cost, fails the run.
- A plan that costs more than the least cost passes. The count of plans at the least cost is
  reported and not enforced.
- The measurement samples and proves nothing. It covers small goals in a handful of small worlds,
  because an exhaustive search can cover no others. Worlds with hundreds of like objects, large
  maps, and costs the host computes are outside it. A comparison of searches on this fixture alone
  would favour a forward search, and should not be accepted without reference answers for such
  worlds from another source.
- The worlds can become the new named example that search changes are tuned to. Adding a world is
  cheap and reviewed.
- An iteration limit hides gains that need more iterations. The summary counts the calls that
  ended on each limit, so the hidden part is visible as a number.
- No time is recorded. Work a search does outside its node counts is not measured here. Time and
  memory belong to the benchmarks.
- Every port's normal test run grows. The budget is 60 seconds for each port, for all
  configurations together. (Raised to 120 seconds on 2026-12-29, when ADR-0016's strategies made it
  three configurations; the fixture's README has the measured times.) The bounds are 500 iterations and 100,000 created nodes for each call,
  set from each port's time on the CI runner, and the fixture's recorded bounds are the record.
  Changing them changes the yardstick, so it regenerates every baseline in the same change.
- `tools/` gains a fourth tool. It runs the TypeScript port from source, as the plugin's example
  check does ([ADR-0013](0013-agent-plugins-are-guidance-checked-against-the-loader.md)), and
  imports only the port's entry point, as the visualizer does
  ([ADR-0015](0015-visualizer-is-an-unpublished-tool-over-the-typescript-port.md)).
- The bounds and the baseline need two other changes first: `deterministic-candidate-order`, so
  that an outcome decided by a bound is the same in every run and port, and `created-node-limit`,
  for the second bound. Until both land the fixture holds worlds and reference answers only.
