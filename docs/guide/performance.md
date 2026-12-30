# Performance

*"Will Planter fit my game?"* This page answers that question from measurements, not intuition: how
search cost scales along Planter's four axes, a frame-budget rule of thumb for GOAP-scale domains,
what the three levers a host controls (candidate ordering, cost functions, planner bounds) actually
buy, and how the repository catches a performance regression before it ships. Every number below
names the benchmark and the run that produced it — see
[`openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md`](../../openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md)
for the full design, including why nodes expanded (not wall-clock) is the primary regression
signal.

> **Every benchmark on this page measures the `backward` strategy.** It was the only search when the
> figures were taken, and the benchmarks now name it. The default is `forward`. What is known about its
> speed is in [Forward and backward](#forward-and-backward).

## Forward and backward

The strategies pay for different things
([Concepts § Choosing the search](concepts.md#choosing-the-search)):

- **`forward` and `forwardFast`** list every step that could ever apply, on every call, and then search
  states. In a large world the list can cost more than the search.
- **`backward`** lists nothing and starts at once, and its search can grow without a plan in sight. On
  the solve-rate fixture, with a limit of 500 iterations, it solves 388 of the 623 solvable goals of
  the audit's six worlds, and `forward` solves all 623.

Neither is always the faster one. The Rust port's `strategies` benchmark times worlds from
[ADR-0016](../adr/0016-planning-strategies.md) that the fixture does not hold. These are the times on the
sandbox reference machine on 2026-12-29, at the default bounds and a timeout of 5 s. The last two columns
are the ADR's own figures, from the spike:

| World and goal | `forward` | `forwardFast` | `backward` | Spike, backward repaired | Spike, forward |
|---|---|---|---|---|---|
| Tactics map, 100 positions, two objectives | 6.5 ms median, 17 ms worst | 6.1 ms median, 9.8 ms worst | 23 ms median, 60 ms worst | 4.4 ms median, 123 ms worst | 7.3 ms median, 17 ms worst |
| Same map, three objectives | 35 of 35 solved, 19 ms median, 51 ms worst | 35 of 35 solved, 8.6 ms median, 14 ms worst | 22 of 35 solved, 41 ms median, 103 ms worst | 28 of 35 solved, 176 ms median | 35 of 35 solved, 21 ms median, 60 ms worst |
| Same map with health and ammunition as numbers, two objectives | 21 of 21 solved, 25 ms median, 311 ms worst | 21 of 21 solved, 10 ms median, 274 ms worst | refuses the model | not measured | not measured |
| 300 trees that are all alike, three-part goal | 0.87 ms | 0.70 ms | 0.05 ms | 0.1 ms | 6 ms |
| Store of 300 items, one delivery | 2.9 ms | 2.6 ms | 386 ms | 0.3 ms | 16 ms |
| Store of 300 items, two deliveries | 56 ms | 4.8 ms | iteration limit, after 1.7 s | 5,000-node limit | 96 ms |

The spike's backward search had an estimate and a queue order that no release has, so compare it with
`backward` only to see what those would be worth. The spike's forward figures for the trees and the store
are the ones that detect interchangeable objects, as `forward` does. A median and a worst time are over
the goals that were solved.

**Numbers and a budget of a few milliseconds.** In the row with numbers each enemy has 6 health and
the agent carries at most 2 rounds, which it can restore. The figures are the slower of two runs. Next
to the plain map, the median call takes about four times as long under `forward` and about one and a
half times as long under `forwardFast`, and the worst call is far slower under both. So on a map this
size, planning with numbers does not fit a budget of a few milliseconds, not even for the median goal:

- Plan off the game loop, and let the agent act on its last plan until the new one arrives.
- Use `forwardFast` when a plan that is not the cheapest will do.
- Set a `Timeout`, because the worst call took more than ten times the median. A call that times out
  returns a failure and no plan, so the host needs something for the agent to do in that case.

Run it from `rust/` with `cargo bench -p planter-language --bench strategies`.

So leave the default alone unless a measurement on your own world says otherwise. The levers below
that belong to `backward` alone are candidate ordering, `BranchOverTiedConditions` and
`MaxSelectionRevisits`.

`MaxGroundSteps` (default 500,000) bounds the memory the list takes, and not the time it takes to
build. A host with a very large model sets a `Timeout`, which is checked while the list is built.

## How to read these numbers

Three runs are cited throughout:

- **Hosted CI baseline** — `dotnet/benchmarks/baselines/benchmark-baseline.json`, produced on a
  `ubuntu-latest` GitHub Actions runner (AMD EPYC 7763, 2 logical cores), CI run
  [28894999606](https://github.com/scmccart/Planter/actions/runs/28894999606). It is kept as the
  record behind the figures this page cites. It is no longer what the tier-2 gate compares
  against: hosted runners come with different processors, so the gate measures a pinned
  reference commit on the same runner instead (see
  [Two-tier regression policy](#two-tier-regression-policy)).
- **Local reference machine** — a laptop-class dev machine (Windows 11, Intel Core i7-10875H
  @2.30GHz, 8 physical / 16 logical cores), artifact
  `BenchmarkRun-joined-2026-07-07-16-37-14-report-full.json`. Used for the first three lever
  demonstrations below, which are not yet part of the committed baseline (see
  [Two-tier regression policy](#two-tier-regression-policy)).
- **Sandbox reference machine** — the development sandbox this epic (14) was implemented and
  measured in (Linux, AMD Ryzen 7 8745HS, 8 physical / 16 logical cores, BenchmarkDotNet v0.15.8,
  .NET 10.0.10). Its out-of-process toolchain cannot build BenchmarkDotNet's generated harness
  here, so every figure from this machine is measured **in-process** (`-i`) with a `ShortRun`
  job (`IterationCount=3, LaunchCount=1, WarmupCount=3`) — lower-confidence than the other two
  runs' out-of-process, longer jobs, and not comparable to either of them on wall-clock or
  allocation. Used for the fourth lever below and for confirming this epic moved no
  `NodesExpanded` figure elsewhere on this page (`NodesExpanded` is exact across machines; the
  in-process caveat doesn't apply to it).

Per the design's Non-Goals, wall-clock and allocation numbers are **not** cross-machine promises —
report the *shape* (growth curves, before/after ratios), not an absolute number you should expect
on your own hardware. `NodesExpanded` is the one number that transfers exactly: the planner is
deterministic (Epic 04), so it is identical on every machine for a given problem.

## The four scaling curves

Each axis varies one dimension while the others stay at a small GOAP-scale midpoint, isolating what
that dimension costs (design's scaling-axis matrix). All figures below are
`FactCountBenchmarks` / `SchemaCountBenchmarks` / `CandidateFanoutBenchmarks` /
`PlanLengthBenchmarks`, hosted CI baseline run 28894999606.

**Fact count** (`FactCountBenchmarks.Plan`) — resolve cost tracks the matched functor/arity
bucket's size, not the store's total size; `NodesExpanded` stays flat at 4 across every size:

| FactCount | Mean time | Allocated | NodesExpanded |
|---|---|---|---|
| 50 | 10.87 µs | 12.1 KB | 4 |
| 200 | 26.95 µs | 21.4 KB | 4 |
| 1,000 | 117.27 µs | 74.5 KB | 4 |
| 5,000 | 625.32 µs | 343.1 KB | 4 |

**Schema count** (`SchemaCountBenchmarks.Plan`) — regress-move fanout (every schema's add effects
are probed per open condition); `NodesExpanded` also stays flat, since only one schema is ever
actually selected:

| SchemaCount | Mean time | Allocated | NodesExpanded |
|---|---|---|---|
| 5 | 5.71 µs | 9.75 KB | 3 |
| 20 | 15.17 µs | 29.2 KB | 3 |
| 100 | 64.39 µs | 131.5 KB | 3 |

**Candidate fan-out** (`CandidateFanoutBenchmarks.Plan`) — branching factor from interchangeable
resolve candidates. Time grows with candidate count (more matches to enumerate), but
`NodesExpanded` doesn't, because a RESOLVE-time candidate choice can't change any schema's own
reported cost in this planner's regress-then-resolve architecture (see the candidate-ordering
lever below for the practical consequence):

| CandidateCount | Mean time | Allocated | NodesExpanded |
|---|---|---|---|
| 2 | 4.81 µs | 6.68 KB | 3 |
| 10 | 7.24 µs | 9.89 KB | 3 |
| 50 | 17.90 µs | 24.6 KB | 3 |

**Plan length** (`PlanLengthBenchmarks.Plan`) — where ADR-0001's accepted risk (the lifted
backward heuristic's weakness as plans lengthen) would show up, if it does. Both `NodesExpanded`
and time grow with plan length, roughly linearly at these sizes — no blow-up through 15 steps:

| PlanLength | Mean time | Allocated | NodesExpanded |
|---|---|---|---|
| 3 | 7.62 µs | 13.2 KB | 5 |
| 8 | 27.55 µs | 55.5 KB | 10 |
| 15 | 73.89 µs | 162.6 KB | 17 |

## The interactive-budget rule of thumb

A 60 fps game loop has roughly **16 ms** per frame for everything, planning included. As a concrete
reference point, `GameScenarioBenchmarks.Plan` — the survival-agent GOAP scenario (~40 schemas,
~300 facts, gather/craft/eat/shelter chains with genuine cost trade-offs; see
[`openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md`](../../openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md#the-scaling-axis-matrix))
— plans in:

- **3.03 ms** on the hosted CI baseline (run 28894999606), `NodesExpanded = 164`.
- **3.05 ms** on the local reference machine, `NodesExpanded = 164` (identical node count, per
  determinism — the wall-clock agreement across two quite different machines here is a data point,
  not a guarantee; see [How to read these numbers](#how-to-read-these-numbers)).

That's roughly **5x headroom** inside a single 16 ms frame for a domain at this scale. The four
scaling curves above show Planter staying comfortably under 16 ms even at the largest tested point on
each axis individually (5,000 facts: 0.625 ms; 100 schemas: 64 µs; 50 candidates: 18 µs; 15-step
plans: 74 µs) — so the practical question for "will it fit my game" is less "is Planter fast enough"
and more "does my domain's shape resemble these tested points, or does it combine several axes at
once (many facts *and* many schemas *and* long plans) in a way no single curve captures." If your
domain's rough shape sits at or below the survival-agent's (~40 schemas, ~300 facts, plans of a
handful of steps), 3 ms is your reference number.

For a domain projected to sit close to or over the frame budget, plan off the render thread, spread
planning across frames, or trigger replanning only on goal-relevant state changes rather than every
frame — none of that is a Planter-specific concern, and the bounds below give the tool to fail fast
if a goal turns out to be unreachable instead of eating a frame's budget finding out.

## The three levers

Three benchmark pairs, each a "before" and "after" on the same domain shape, isolating one lever a
host controls. All three are new in this epic and run only locally so far (not yet in the committed
CI baseline) — cited from the local reference machine's
`BenchmarkRun-joined-2026-07-07-16-37-14-report-full.json`.

### Lever 1: candidate ordering

`CandidateOrderingBenchmarks.Plan`, on `DomainGenerator.CandidateFanout`'s 50-candidate fan-out
domain (the same domain the fact-count curve's candidate axis uses), comparing the default order
(when the table was measured, the store's own enumeration; now the canonical condition order, see
the note under the table) against a nearest-first `BackwardStrategy.CandidateOrdering` comparer built from the
generator's declared cost gradient (the pattern
[Tutorial 03: Candidate Ordering](tutorials/03-candidate-ordering.md) walks through by hand):

| Variant | Mean time | Allocated | NodesExpanded |
|---|---|---|---|
| Default order (`UseNearestFirstOrdering=False`) | 18.49 µs | 24.6 KB | 3 |
| Nearest-first (`UseNearestFirstOrdering=True`) | 47.13 µs | 25.2 KB | 3 |

**Since December 2026 the default order is sorted.** With no ordering the planner now sorts a
condition's matching facts into the canonical condition order, so that the same facts give the same
plan in every run (change `deterministic-candidate-order`). The sort runs only when more than one
fact matches. On this 50-candidate domain it is the dearest case in the suite. Measured on the
sandbox reference machine against the commit before the change, in one run:

| Variant | Before | After | Allocated before | Allocated after | NodesExpanded |
|---|---|---|---|---|---|
| Default order | 11.20 µs | 14.78 µs | 30.3 KB | 32.4 KB | 3 |
| Nearest-first | 26.33 µs | 25.88 µs | 31.0 KB | 32.5 KB | 3 |

With an ordering supplied the time is unchanged: the planner sorts the matches once, by the host's
ordering and then the canonical order, where the store used to sort the whole bucket. With 10
candidates the default order costs 9% more time, and with 2 it costs 2%.

`NodesExpanded` **ties** — as the four-curve section above notes, a RESOLVE-time candidate choice
never changes a schema's own reported cost in this planner's architecture, so with genuinely
interchangeable candidates, ordering cannot reduce search effort. The measured time difference here
is comparer overhead (a dictionary lookup per comparison), not search cost. This matches what
Tutorial 03 already teaches: the value of `CandidateOrdering` for an interchangeable-candidate
domain is **choice** (which of several equally valid plans you get; the result is repeatable with
or without an ordering), not raw speed. `openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md`'s remarks on
`CandidateFanoutDomain` explain the mechanism in full. For a domain where the "wrong" candidate
actually leads to a dead end, ordering *does* move `NodesExpanded` — see the cost-function lever
below, which demonstrates exactly that shape.

### Lever 2: cost functions (uniform vs. informative)

`CostFunctionBenchmarks.Plan`, on a domain built so the difference shows up in search effort, not
just plan choice: one real path to the goal, shadowed by 20 dead-end alternatives that all *look*
equally promising to the planner's heuristic (same number of remaining open conditions) and differ
only in declared `ActionCost`:

| Variant | Mean time | Allocated | NodesExpanded |
|---|---|---|---|
| Uniform costs (`UseInformativeCosts=False`, all schemas cost 1) | 139.74 µs | 328.9 KB | 24 |
| Informative costs (`UseInformativeCosts=True`, dead ends cost 5x the real path) | 25.00 µs | 58.6 KB | 4 |

With uniform costs, the 20 dead ends tie with the real path on the open-list priority queue and get
explored (and individually eliminated) one by one before the real path is ever tried —
`NodesExpanded` scales with the number of dead ends. With informative costs, the real path's lower
accumulated cost dominates every dead end's priority at the same heuristic value, so the search
finds it directly without ever touching the dead ends — a **6x** reduction in nodes expanded and a
**5.6x** reduction in wall-clock time, for the exact same resulting plan at the exact same total
cost (the dead ends could never complete, so they were never a real alternative — only the search
effort to rule them out differs). The takeaway for domain authors: costs that reflect genuine
effort differences don't just produce better plans (Tutorial 02's point) — they let the planner
find the answer without exhaustively ruling out every plausible-looking dead end.

### Lever 3: planner bounds (unbounded vs. budgeted failure)

`FailureLatencyBenchmarks.Plan`, on a domain built to be genuinely unsolvable (a 14-stage chain,
each stage shadowed by 14 dead-end alternatives, with the bottom-most stage fact simply absent from
the world) — comparing unbounded search (`MaxIterations = 1,000,000`, enough to let the whole
finite space exhaust) against a tight budget (`MaxIterations = 20`):

| Variant | Mean time | Allocated | NodesExpanded | `PlanningFailureKind` |
|---|---|---|---|---|
| Unbounded (`Budgeted=False`) | 10.45 ms | 24.85 MB | 211 | `SearchExhausted` |
| Budgeted (`Budgeted=True`, `MaxIterations=20`) | 0.99 ms | 2.39 MB | 20 | `IterationLimitReached` |

Unbounded search on this domain takes **~10.6x longer** and allocates **~10.4x more** than the
budgeted variant, because it must visit every dead end at every stage before it can report
`SearchExhausted`. Under default options that result means no plan exists, as
[Tutorial 04: Performance Controls](tutorials/04-performance-controls.md) explains, and it costs
proportionally to the size of the space the search had to cover. A tight `MaxIterations` (or
`MaxPlanLength`) trades that full sweep away for a fast `IterationLimitReached`, the right choice
whenever a host would rather fail fast and move on (or retry with a relaxed goal). Tutorial 04's
"unsolvable vs. under-budgeted" distinction is the caveat: `IterationLimitReached` means "raise
the budget or simplify the domain," never "this goal is impossible". A tripped limit is not always a
small budget either: a six-step goal about fetching a badge from two rooms away runs `backward` to the
default limit of 200,000 created nodes, and `forward` solves it (see [Fetch-and-carry goals](concepts.md#fetch-and-carry-goals)).

**A fast "no" from `backward`.** It searches in passes that revisit more and more of its choices of which
condition to work on, and a goal with no plan is reported only when they are all done
([planner design](../designs/planner.md#preferred-conditions-and-alternatives)). That can take many
more nodes than the first pass alone, or trip a bound: in the solve-rate fixture's blocks world, 52
of the 99 goals with no plan exhaust under a limit of 2,000 iterations with
`MaxSelectionRevisits = 0`, and none does by default. A host that polls many goals can set the
option to 0. `SearchExhausted` then means only that this search found no plan. A goal the first pass
solves costs the same either way.

[Epic 14](../../openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/proposal.md) re-checked this table's
`NodesExpanded` column against the current planner, since that epic changed exactly the kind of
search behavior (condition selection, step reuse) that could move it: both figures, 211 and 20,
are unchanged.

On a domain where operators can regress without bound, an unsolvable goal can search far deeper
than this table's 211-node example: the complete clobber check ([ADR-0009](../adr/0009-complete-clobber-check-through-nogoods.md))
lets a branch survive under a recorded constraint rather than pruning it outright, so the search can
go on regressing where a more conservative check would have stopped it sooner. Set a `Timeout` or
`MaxPlanLength` for domains that may regress indefinitely, rather than relying on `MaxIterations`
alone.

**What each cap bounds.** `MaxIterations` counts nodes taken off the open list. One expansion can
put thousands of nodes on it, so the iteration cap alone bounds neither memory nor time: the
December 2026 audit found two small generated worlds that exhausted 2 GiB under the default cap.
`MaxNodesCreated` counts nodes put on the open list, the first one included, and defaults to
200,000. It bounds how many nodes a call holds. On those two worlds the Rust port now returns
`NodeLimitReached` at a peak of 204 MiB and 247 MiB. It bounds a count, not bytes: a node grows
with its open conditions and its plan, so a domain with large nodes uses more memory at the same
count. Neither cap bounds time, because a search can reject candidates for a long while without
creating a node. The planner gives up a way of applying an operator as soon as a deleted fact rules
it out, which removes the worst known case, but that is not a bound. Set a `Timeout` for that. Cancellation and the timeout are checked before each
candidate child, so they end a call promptly even inside one very wide expansion
([ADR-0019](../adr/0019-a-created-node-limit-bounds-a-planning-call.md)).

### Lever 4: multi-condition goals (discharge enumeration and the selection scan)

Every benchmark above — and every benchmark that predates Epic 14 — plans toward a single-condition
goal. None of them can exercise what a multi-condition goal costs: discharge enumeration (checking,
at every regress move, whether the chosen operator instance's add effects also satisfy *other* open
conditions) and the consumer-first selection scan (choosing among tied-best open conditions by
whether one's achievers supply another's precondition), both specified in
[ADR-0008](../adr/0008-step-reuse-in-regression.md) and `docs/designs/planner.md`.
`MultiConditionBenchmarks.Plan` closes that gap: the woodcutter domain (`GetAxe`, `ChopLog(?tree)`,
`MakeFirewood(?tree)`) over 20 mature trees, goal `[hasFirewood, felled(tree7)]` — the same case
ADR-0008 calls "one chop serves two goal conditions," where `ChopLog(tree7)` discharges both
conditions in one step.

Measured on the sandbox reference machine (in-process, `ShortRun`; see
[How to read these numbers](#how-to-read-these-numbers) — not comparable to the hosted CI or
Windows reference figures above), before and after this epic's step-reuse rules landed:

| Variant | Mean time | NodesExpanded | Result |
|---|---|---|---|
| Before Epic 14 (positional selection, no discharge) | 7.19 µs | 3 | `SearchExhausted` |
| After Epic 14 (default options) | 20.32 µs | 7 | plan, cost 7 (`GetAxe, ChopLog(tree7), MakeFirewood(tree7)`) |

Before this epic, this goal was simply unreachable — the planner gave up after 3 nodes because
regressing `ChopLog(tree7)` only ever discharged the one condition it was selected for, never the
second condition its own add effects already satisfied. After, discharge enumeration finds the
7-node, cost-7 plan directly. The ~2.8x time increase alongside the node increase is expected and
is not a regression: this is a previously-`SearchExhausted` goal now doing the additional work of
actually finding a plan, not the same search taking longer.

### What `BranchOverTiedConditions` costs

The default selection rule (consumer-first among tied-best open conditions, falling through to a
canonical order) sees a reuse opportunity only one regression deep. Under default options a later
pass finds the plan the rule could not see. `BackwardStrategy.BranchOverTiedConditions` (Rust:
`PlannerOptions::branch_over_tied_conditions`) prefers *every* tied-best condition instead of one, so
the first pass finds it, sometimes with a cheaper plan — at a node-count cost the host should see
before turning it on. With the option unset, `NodesExpanded` for every corpus
scenario holds at or below the figures the epic's Verification Gates commit to; with it set:

| Scenario | Off | On | Multiplier |
|---|---|---|---|
| `Domains/survival-agent` | 164 | 6,653 | ~40.6x |
| `Domains/blocks-world-sussman` | 17 | 730 | ~42.9x |

Both figures are re-measured here against the current Rust planner (not copied from any design
doc). `survival-agent` lands exactly on the numbers `openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/design.md`
recorded from its own spike, unchanged since — its clobber structure is deliberately collision-free
(see the corpus scenario's own description), so [ADR-0009](../adr/0009-complete-clobber-check-through-nogoods.md)'s
complete clobber check has nothing to constrain there. `blocks-world-sussman`'s figures moved from
the Epic 14 design's 12/395: ADR-0009's complete check no longer prunes a branch merely because
`on(?x, ?y)`'s delete is unifiable with a needed `on` condition, so both the off (12 → 17) and on
(395 → 730) node counts rose — the same `on(?x, ?y)`-vs-`on` clobber that moved the off value in
[Task 3's corpus pin](../adr/0009-complete-clobber-check-through-nogoods.md) also feeds every
tied-branch copy the option explores. The multiplier is domain-shaped, not fixed — it grows with how
many conditions are tied for fewest candidates at each node, which is why survival-agent (many
similarly-easy open conditions) still pays a comparable order of magnitude to sussman even though
sussman's own branching cost grew under this epic. The
corpus scenario `Domains/reuse-beyond-selection-branching.json` pins the option's *purpose* (a
goal the rule cannot reach in the first pass becomes reachable there at 62 nodes) identically in both .NET and
Rust, which is the cross-language evidence that the cost and the capability are the same feature in
both ports. Turn this on only for a goal you've confirmed needs it — not as a default-on setting —
and expect to pay roughly one to two orders of magnitude more search for it.

## Memory behavior

`GameScenarioBenchmarks.Plan` (`[MemoryDiagnoser]`, hosted CI baseline run 28894999606) allocates
**5,938,608 bytes (~5.66 MB)** per planning call on the ~40-schema, ~300-fact survival-agent
domain, with **zero Gen2 collections** across the run. Per Epic 04's design, the planner holds no
state across calls — every allocation (search nodes, substitutions, the open-list priority queue)
is scoped to the single `Planner.Plan` invocation and reclaimed by ordinary Gen0/Gen1 collection;
nothing is retained long enough to be promoted to Gen2, and there is no planner-held cache to leak
across repeated calls.

Allocation tracks search effort, not domain size directly: the cost-function lever's dead-end
domain allocates 328.9 KB when the search must visit 24 nodes (uniform costs) versus 58.6 KB for
the same domain visiting only 4 nodes (informative costs) — the same ~6x ratio as `NodesExpanded`.
The failure-latency lever shows the same pattern at a larger scale: 24.85 MB for 211 nodes
(unbounded) versus 2.39 MB for 20 nodes (budgeted). A host budgeting memory, not just time, gets
the same lever: fewer nodes expanded means less allocated, whichever of the three levers gets you
there.

## Two-tier regression policy

Performance regressions are caught two ways, matching how noisy each signal is.

**Tier 1 — deterministic, every PR.** [`tests/Planter.Tests/SearchEffortTests.cs`](../../dotnet/tests/Planter.Tests/SearchEffortTests.cs)
asserts `NodesExpanded <= budget` for 10 pinned problems — the Epic 06 corpus domains plus one
midpoint problem per scaling axis — against budgets committed in
[`benchmarks/baselines/budgets.json`](../../dotnet/benchmarks/baselines/budgets.json), each set ~10% above
its last measured value:

| Problem | Budget |
|---|---|
| `firewood-basic` | 7 |
| `firewood-choice` | 7 |
| `kettle-boiling` | 7 |
| `blocks-world-stack` | 10 |
| `blocks-world-sussman` | 19 |
| `fact-count-midpoint` | 5 |
| `schema-count-midpoint` | 4 |
| `candidate-fanout-midpoint` | 4 |
| `plan-length-midpoint` | 11 |
| `survival-agent` | 180 |

Because the planner is deterministic, a breach here is a genuine search-behavior regression (a
heuristic, ordering, or clobber-check change) — never machine noise — and it runs in the normal
`dotnet test` pass in well under a second. The test also warns ("RATCHET WARNING") whenever a
measured value falls below 70% of its budget, so a budget that's drifted far above what the planner
actually needs gets flagged for manual tightening rather than quietly rotting. Budgets are data: a
breach is never fixed by editing `budgets.json` in the same PR without justification in the PR
description — the number is the review artifact.

**Tier 2 — wall-clock and allocation, out-of-band.** [`.github/workflows/dotnet-benchmarks.yml`](../../.github/workflows/dotnet-benchmarks.yml)
runs on `workflow_dispatch` and a weekly schedule (Monday 06:00 UTC) on an `ubuntu-latest` runner.
It runs the full BenchmarkDotNet suite twice in one job on the same runner: once on the **reference
commit** pinned in
[`dotnet/benchmarks/baselines/reference-commit`](../../dotnet/benchmarks/baselines/reference-commit),
and once on the commit under test. Then
[`benchmarks/compare-baselines.cs`](../../dotnet/benchmarks/compare-baselines.cs) compares the two
reports. A **regression is >50% slower mean time or >30% more allocation on any benchmark** —
deliberately generous, because hosted-runner noise is real and tier 1 already catches the subtle
stuff. A benchmark present on only one side of the comparison (one added after the reference
commit, say) is reported informationally and never counts as a breach. A breach fails the run and
opens a GitHub issue naming the offending benchmarks and both commits; the run summary names the
processor both sides ran on.

Both sides run on the same machine because the machine matters more than the noise. `ubuntu-latest`
runners come with different processors: between November and December 2026 the same commit ran the
fact-count benchmarks at 0.85× the July baseline on an AMD EPYC 9V74 and at 2.27× on an Intel Xeon
Platinum 8573C. Against a recorded baseline, that commit failed the gate three weeks out of six (issues
#29–#31). Comparing on the same runner cancels the machine out, which leaves the code.

**Accepting a performance change:** move the pin. Put the full SHA of a commit that includes the
change into `reference-commit`, in the PR that explains why the change is legitimate. The workflow
rejects anything but a full 40-character SHA, so the pin only moves through a reviewed edit.

**One-off comparisons:** dispatch the workflow by hand with the `reference` input set to any SHA,
tag, or `origin/<branch>` that is already on `main` (the reference tree is built and run, so only
landed code may be used). For example, to see whether a slowdown predates a given change, run on the
current commit against an older one. The pin does not move.

## Where to go next

- [Tutorial 03: Candidate Ordering](tutorials/03-candidate-ordering.md) and
  [Tutorial 04: Performance Controls](tutorials/04-performance-controls.md) — the two levers'
  public API, with worked examples.
- [`openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md`](../../openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md) —
  the full design behind every number on this page, including the scaling-axis matrix and the
  regression-policy design decisions.
- [`docs/adr/0001-lifted-backward-search-over-prolog-style-fact-store.md`](../adr/0001-lifted-backward-search-over-prolog-style-fact-store.md) —
  the architecture choice (weaker heuristic, in exchange for simplicity) the plan-length curve
  measures the cost of.
- [`docs/adr/0008-step-reuse-in-regression.md`](../adr/0008-step-reuse-in-regression.md) and
  [`openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/design.md`](../../openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/design.md) —
  the discharge and consumer-first selection rules the fourth lever and `BranchOverTiedConditions`
  measure the cost of.
