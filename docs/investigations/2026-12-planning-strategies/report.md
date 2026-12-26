# Planning strategies: which searches earn a place

Written 2026-12-26. Repository `main` at `5bf2fe7`, untouched by the investigation.
Everything here was run in a scratch copy of the Rust port outside the repository. Paths below are
relative to this folder; [README.md](README.md) maps each one, lists the run behind every results
file and says how to rebuild the scratch copy. The .NET and TypeScript ports were not run.

The [December 2026 audit](../2026-12-planner-audit/report.md) found that the planner solves 311 of
623 solvable goals on six small worlds, and 16 of 174 on the two with movement. This investigation
asks what would do better: a repaired backward search, a forward search, or facts about the model
that the planner is told and trusts. The first game the answer has to serve is a real-time tactics
autobattler, so a tactics world was written for it.

## Summary

1. **Backward search can be repaired a long way.** Three changes together take it from 311 to 478 of
   623 solvable goals, every plan the cheapest: revisit the choice of condition, use an estimate
   computed from a relaxed world, and take the node nearest the goal first among equals. It still
   proves only 61 of 356 impossible goals and still fails half of the movement goals.
2. **Forward search solves every goal on the six small worlds.** 623 of 623 with the cheapest plan,
   356 of 356 impossible goals proved, in about 0.1 s for all of them. The repaired backward search
   took 153 s to solve 478.
3. **On the tactics map forward is ahead once a goal has two or three objectives.** At 100 positions
   with moves priced by distance, three objectives take 21 ms at the median and 60 ms at worst, and
   every goal is solved. Backward solves 28 of 35 with a median of 176 ms.
4. **Forward loses where there is a lot to list.** It is slower than backward on easy goals in worlds
   with hundreds of objects, and neither search handles three objectives at 400 positions. Dropping
   steps that cannot matter and detecting objects that are alike recover much of the first loss.
5. **Today's cost callback cannot price a move by its distance.** A scratch change that lets it do so
   shows that pricing a step once, as the planner does now, returns the cheapest plan for as few as
   a fifth of the goals.
6. **Declared limits cut some searches sharply and prove impossible goals.** One goal fell from
   2,280 nodes to 39. On the movement worlds the count of impossible goals proved rose from 1 to 103
   of 166. Limits did nothing for goals that deliver two or three things.
7. No run returned a plan that failed validation, and the cheapest costs were checked three
   independent ways with no disagreement.

The numbers come from one machine, one port and a harness that was changed as the work went on.
Section 8 lists what that leaves open.

## 1. The searches compared

- **Today** is the planner as it is on `main`.
- **The bundle** is the backward search with three scratch changes:
  - *Always revisit.* When the search selects a condition to work on, it also keeps the option of
    working on any other one. The audit named the lack of this as the single cause of the
    selection problems.
  - *A relaxed estimate.* Once per call, the harness works out the cheapest cost of reaching every
    fact if nothing were ever deleted. A node's estimate is the dearest of its open conditions under
    those costs, with conditions that share an unbound variable matched together. It never
    overestimates. A node whose estimate says a condition is unreachable is dropped.
  - *Nearest first.* Among nodes of equal total, the one with the lowest estimate leaves the queue
    first, then the newest. Today the oldest leaves first.
- **Forward** is a forward A\* search written for this investigation. Once per call it lists every
  ground step whose preconditions can ever hold. States are sets of the facts that some operator adds
  or deletes, and a state reached twice is kept at its cheaper cost. A goal with variables becomes
  one free final step per way of satisfying it. It was run with three estimates: `blind` (none),
  `hmax` (the dearest goal condition in the relaxed world, never overestimates) and `hadd` (the sum,
  which can overestimate).

Cheapest costs come from three sources that share no search code: forward with `blind`, the audit's
naive forward oracle, and the bundle. They agree on every goal where more than one of them answered
(`harness/summ_fwd.py` prints the disagreements; there are none).

## 2. The tactics world

One unit on a grid decides where to stand, which skill to use and on whom. The host computes range
and cover before each call and passes them as facts. The map is folded: one `MoveTo(?from, ?to)`
moves between any two positions. Goals are one, two or three objectives out of taking an enemy down,
being in cover, healing an ally and having a loaded rifle. Sizes run from 6 positions to 400; most
measurements use 16, 36 and 100 positions (114, 191 and 400 facts).

Today's planner on this world (`results/run_tactics_sml.txt`, `run_heur_tactics-*_mode0.txt`):

- One objective: every goal solved, in 4 to 41 nodes up to 36 positions. A goal with a free target,
  `down(?e)`, chooses the cheapest target, skill and position by itself.
- Two objectives: 10 of 15 at 16 positions, 11 of 21 at 36 and 7 of 21 at 100. The failures are the
  pairs that need two different positions, and they run to the node limit.
- Three objectives: 6 of 20 at 16 positions and 7 of 35 at 36.
- With enemy health written as a counter (`worlds/hp/`), 15 of 20 goals are solved and 9 of those
  plans are the cheapest (`results/run_tactics_hp.txt`).

## 3. Repairing the backward search

**Always-revisit is what makes the failing pairs solvable.** With it alone, every pair at 16 and 36
positions is solved with the cheapest plan (`results/run_two_complete.txt`). With today's selection,
neither the new estimate nor the new queue order changes the count: pairs stay at 11 of 21 and 7 of
21 (`results/run_heur_tactics-*_mode0.txt`).

**The estimate and the queue order make it cheap.** At 100 positions, with always-revisit
(`results/run_heur_tactics-xl_mode2.txt`):

| Estimate, queue order | Two objectives: worst nodes | Three objectives: solved of 35 |
|---|---|---|
| Today's, oldest first | 8,893 | 23 |
| Today's, nearest first | 1,341 | 34 |
| Relaxed, oldest first | 2,810 | 25 |
| Relaxed, nearest first | 344 | 35 |

The cause of the large counts is that a tactics goal has many plans of equal cost, one for each
usable position. With the oldest node first, every partial plan at one cost is expanded before any
is finished.

**On the audit's six worlds** (623 solvable and 356 impossible goals, always-revisit, 2,000 nodes
and 10 s per goal; `results/run_heur_six_*.txt`, summary in `results/summ_six.txt`):

| Estimate, queue order | Solved | Cheapest plan | Impossible proved |
|---|---|---|---|
| Today's, oldest first | 396 | 395 | 61 |
| Today's, nearest first | 412 | 402 | 61 |
| Relaxed, oldest first | 440 | 440 | 61 |
| Relaxed, nearest first (the bundle) | 478 | 478 | 61 |

Today's planner with 20,000 nodes solves 311, and 259 of its plans are the cheapest
(`results/run_six_tie0.txt`). It reports 159 of the impossible goals as impossible, but it says the
same of 104 solvable goals, so its answer proves nothing. None of the four rows above reports a
solvable goal as impossible.

By world, the bundle solves blocks 70 of 73, courier 30 of 80, keys 47 of 94, kitchen 80 of 92,
lumberjack 165 of 174 and smith 86 of 110. No configuration returned a plan for an impossible goal.

Three things qualify the result:

- The new queue order is not a gain by itself. With today's estimate it solves 412 goals, up from
  396, but 10 of its plans are not the cheapest, up from 1. On three blocks goals the bundle fails
  where today's estimate with the new order succeeds.
- The limit matters, and so does memory. At 20,000 nodes the bundle solves blocks 73 of 73, kitchen
  88 of 92, lumberjack 173 of 174 and smith 97 of 110 (`results/run_fast20000_six_*.txt`). The
  courier run was killed by a 2 GB cap after 11 goals and the keys run was stopped at 1.6 GB
  (`results/incomplete/`).
- The movement worlds stay about half solved: 77 of 174.

**The estimate was first too slow, then fast enough.** The first version took 21 ms per call at 400
facts and about 200 µs per node. A second version with the same values, built on an index by
argument, takes 0.3 ms per call and is 20 to 35 times cheaper per node. With it, on the tactics map
with flat costs, the bundle solves every goal with the cheapest plan; at 100 positions two
objectives take 0.4 ms at the median and 12.5 ms at worst, and three take 8 ms and 185 ms
(`results/run_fast_tactics-*.txt`).

## 4. Pricing a move by its distance

In the tactics files every move costs 2, so a plan that walks across the map costs the same as one
that takes a single step. A host would price a move by its distance through the cost callback.

**Today's callback cannot do it.** It receives the bindings and the state, and the planner renames
each step's variables, so the function cannot find its own step's arguments. The planner design says
so in its note for authors of cost functions. The scratch planner publishes the step's arguments
around each call.

**Pricing once is not enough.** The planner prices a step when the step is chosen. In a backward
search the move's start, and often its end, are not yet known then, so the function can only return
its lowest value. Three configurations were compared with a move costing 1 plus the distance
(`results/run_dist_base1_*`, summary by `harness/summ_dist.py`). At 100 positions:

| Pricing | One objective | Two objectives | Three objectives |
|---|---|---|---|
| Once (today's rule) | 7 of 7 solved, 2 cheapest | 21 of 21 solved, 4 cheapest | 35 of 35 solved, 9 of 29 cheapest |
| Again at every node | 7 solved, all cheapest | 21 solved, all cheapest, worst 1,153 ms | 17 of 35 solved |
| Again, and the estimate prices every ground move | 7 solved, median 0.24 ms, worst 53 ms | 21 solved, median 4.4 ms, worst 123 ms | 28 of 35 solved, median 176 ms |

Priced once, plans cost 1.2 to 1.4 times the cheapest on average and 1.8 times at worst. Priced
again, every plan found is the cheapest. The third row asks the callback about 20,100 times per
call at 100 positions, which takes about 4 ms.

Two more results:

- **A move needs a fixed cost as well as its distance.** With distance alone, one long move costs
  the same as every chain of shorter moves. One objective at 100 positions then took 3,375 nodes
  and 751 ms, and both 100-position runs were killed by the memory cap before they finished
  (`results/run_dist_{again,ground}_tactics-xl.txt`).
- **Forbidding two moves in a row did not help.** The `worlds/rested/` models give the same cheapest
  costs and are slower: two objectives at 100 positions took 17 ms at the median and 627 ms at
  worst, against 4.4 and 123 (`results/run_dist_nochain_ground_tactics-*.txt`; the 100-position run
  was stopped after 20 of its 35 three-objective goals). Chains of moves are not what makes these
  goals expensive.

## 5. The forward search

**The six audit worlds** (`results/run_fwd_six_*.txt`):

| | Today | The bundle, 2,000 nodes | Forward, `hmax` |
|---|---|---|---|
| Solvable goals solved, of 623 | 311 | 478 | 623 |
| With the cheapest plan | 259 | 478 | 623 |
| Impossible goals proved, of 356 | none reliably (section 3) | 61 | 356 |
| Time for every goal | 416 s | 153 s | 0.08 s |

`blind` gives the same counts as `hmax` in 0.10 s. `hadd` solves every goal and returns the cheapest
plan for 607. These worlds have 10 to 25 ground steps and 12 to 20 changing facts each, so a forward
search visits few states.

**The tactics map with moves priced by distance** (`results/run_fwd_base1_tactics-*.txt`, summary by
`harness/summ_fwd.py base1`). Times include listing the ground steps, which takes 0.4, 1.1 and 6.2 ms
at 16, 36 and 100 positions. Median and worst, in ms:

| Goals at 100 positions | Backward (third row above) | Forward `hmax` | Forward `blind` |
|---|---|---|---|
| One objective | 0.24 / 53 | 6.3 / 8.1 | 6.2 / 8.4 |
| Two objectives | 4.4 / 123 | 7.3 / 17 | 7.1 / 9.4 |
| Three objectives | 176 / 1,932, 28 of 35 solved | 21 / 60 | 11 / 21 |

Forward solves every goal at every size with the cheapest plan under `blind` and `hmax`. At 36
positions three objectives take 4.5 ms at worst, against 240 ms backward. `hadd` is no faster here
(10 ms median, 25 ms worst on three objectives) and returns the cheapest plan for 13 of 35, costing
1.16 times the best on average and 1.78 times at worst.

With flat costs at 100 positions forward still solves everything, but backward is ahead at the
median: three objectives take 8 ms backward, 18 ms with `blind` and 73 ms with `hmax`
(`results/run_fwd_flat_tactics-xl.txt`).

## 6. Where forward loses, and what recovers it

**Many objects that are alike** (`results/run_scale_trees.txt`). The goal is two named trees felled
and firewood in hand. Times are search time; listing the ground steps adds under 1 ms.

| Trees | Backward | Forward `hmax` | Forward `blind` |
|---|---|---|---|
| 10 | 9 nodes, 0.08 ms | 0.09 ms | 0.4 ms |
| 100 | 9 nodes, 0.12 ms | 38 ms | 352 ms |
| 300 | 9 nodes, 0.14 ms | 1,057 ms | expansion limit |

Backward's node count does not change with the number of trees. Forward has to consider chopping
every tree in every state.

**Things to do that no goal needs** (`results/run_fwd_base1_tactics-xl-loot*.txt`). Adding 40
pick-ups to the 100-position map takes forward's worst time on three objectives from 60 ms to 458 ms
with `hmax` and from 21 ms to 481 ms with `blind`. Backward's costs are the same and its node counts
do not rise (`results/run_dist_base1_ground_tactics-xl-loot*.txt`).

**A large map** (`results/run_fwd_base1_tactics-xxl.txt`, `run_dist_base1_ground_tactics-xxl.txt`).
At 400 positions there are 160,762 ground steps. Listing them takes about 120 ms per call and `hmax`
costs about 2 ms per state. With `blind`, one objective takes 0.2 to 3 ms of search, two take 3 to
400 ms, and two of three three-objective goals reach the expansion limit. Backward does no better:
one single objective takes 585 ms and every three-objective goal reaches a limit.

Three ways of skipping work were tried in the forward search.

**Dropping steps that cannot lead to the goal** (`PRUNE`, `results/run_fwd_base1p_*`). A ground step
is kept only if something it adds is needed by the goal or by a kept step. No cost changed on 378
compared results. The cost of the 40 pick-ups disappears: three objectives are back to 52 ms at
worst with `hmax` and 17.5 ms with `blind`. A goal of four named trees keeps 6 of 602 steps at 300
trees and takes 0.13 ms. It does not help when any object will do (the goal with firewood keeps
every tree) and it does not help the large map (160,330 of 160,762 steps stay, since every position
can be a stepping stone).

**Detecting objects that are alike** (`SYM`, `results/run_scale_trees_sym.txt`). Constants that no
operator or goal names are grouped when swapping two of them leaves the initial facts unchanged.
Among members of a group in the same situation, only the first may act. At 300 trees the goal above
drops from 1,057 ms to 0.56 ms of search with `hmax`, and four named trees from a timeout to 5.6 ms.
Expansion counts no longer grow with the number of trees. Listing the steps and detecting the groups
takes 4 to 5 ms at 300 trees, so backward's 0.14 ms is still far ahead on these goals.

Detection was wrong once. With moves priced through the callback, positions were grouped as alike
and three goals came back 1 dearer than the cheapest. A host cost function can tell two objects
apart in a way no fact shows. After keeping every object that reaches such an operator distinct, 0
of 2,084 results differ from the runs without detection (`results/run_fwd_sym_six_*.txt`,
`run_fwd_base1ps_tactics-xl.txt`, `run_fwd_flatps_tactics-xl.txt`).

**Trusting that an operator never needs to follow itself** (`NOCHAIN`,
`results/run_fwd_base1pn_tactics-xxl.txt`). Told this about `MoveTo` at 400 positions, the search
keeps about 40,000 of 160,000 steps when cover is not in the goal, and 158,000 when it is. `blind`
then solves all nine goals tried: two objectives in 4 to 95 ms and three in 81 to 965 ms. With
`hmax` three objectives take 1.4 s or more. It helps two to four times and is not enough.

**A warehouse** (`results/run_wh_*`, table by `harness/summ_wh.py`) puts movement and many objects
together: a robot carries one thing at a time between six rooms holding 10, 100 or 300 things.

- Backward's node counts are the same at every size. Easy goals take 11 to 23 nodes and 1 ms or
  less.
- Forward with detection solves the goal of delivering two things in 3 to 96 ms. Backward reaches
  its 5,000-node limit on that goal at every size, and forward without detection fails it from 100
  things up.
- With detection and pruning, forward's expansion counts do not grow with the number of things.
- On easy goals at 300 things forward takes 14 to 17 ms, nearly all of it setup, against under 1 ms
  backward.
- Nobody solves the goal of delivering three things.

## 7. Limits a model could declare

A limit here is a statement such as "the robot is in at most one place" or "at most two things are
held". The planner is told it and does not verify it. In the backward search a node is dropped when
its open conditions would break a limit, and a goal that breaks one is impossible before any search.

**One value at a time** (`results/run_inv2000_six_*.txt`, `run_wh_back*`). The limits were the
audit's two forms: facts that agree on their first arguments cannot both hold, and no fact of one
kind holds with any of another.

| World | Without limits | With limits |
|---|---|---|
| Courier, solvable goals solved, of 80 | 30 | 41 |
| Courier, impossible goals proved, of 92 | 0 | 68 |
| Keys, solvable goals solved, of 94 | 47 | 47 |
| Keys, impossible goals proved, of 74 | 1 | 35 |
| Warehouse, "item 1 in the lab and the robot back at the depot" | 2,280 nodes, 446 to 808 ms | 39 nodes, 1.8 ms |
| Warehouse, five impossible goals proved | 0 | 4, at 0 nodes |
| Warehouse, deliver two things, deliver three things | node limit | node limit |
| Tactics, 100 positions, 63 goals | | no cost changed; five goals took 2 nodes fewer |

The fifth impossible warehouse goal, a thing both in a room and held, needs a limit that spans two
kinds of fact for each thing, which those two forms cannot say.

**At most k** (`results/run_th_*`). The two-handed warehouse was run with no limits, with the
one-at-a-time limits (the robot in one place, a thing in one room, a thing in one hand, a hand
holding one thing), with "at most two things held" alone, and with both. The numbers are the same at
20 and 100 things.

| Goal | None | One at a time | At most two held | Both |
|---|---|---|---|---|
| Item 1 in the lab, robot at the depot | 2,656 nodes, 488 ms | 44 nodes, 2 ms | 2,656 nodes | 44 nodes |
| Hold three things, hands not named | node limit | node limit | impossible, 0 nodes | impossible, 0 nodes |
| Two things in one hand | node limit | impossible, 0 nodes | time limit | impossible, 0 nodes |
| A thing in two rooms; the robot in two places | node limit | impossible, 0 nodes | node limit | impossible, 0 nodes |
| Two things to two rooms; three things to one room | node limit | node limit | node limit | node limit |

"At most two" changed no solvable goal. It proved one goal impossible that the one-at-a-time limits
could not.

Not run: a limit of the form "at least k", a limit of the form "this fact never holds", a limit over
two kinds of fact with a key, and any use of limits in the forward search. Neither search has a way
to use "at least" without negation, and the relaxed estimate already finds most facts that can never
hold; both are reasons for not running them, not results.

## 8. What this does not show

- **One port, one machine, rough times.** Only the Rust port was run. Times are single runs on a
  workstation under a memory cap, with other work going on. Read them as orders of magnitude.
- **The forward search is a spike.** It is about 300 lines in a test file. It grounds eagerly, holds
  at most 2,560 changing facts, and reports nothing to the search observer.
- **The forward search is not reproducible in its expansion counts.** Repeating runs for this report
  changed the counts on 55 to 78 of about 500 results in two of three worlds, with no change to any
  `blind` or `hmax` cost. `hadd` costs changed on four results, so "607 of 623" and "13 of 35" above
  can move by a few. A real forward search needs a fixed order, as the audit's determinism finding
  asks of the backward one.
- **Operators with a parameter that no precondition binds were not run forward.** The forward search
  cannot list their steps. On the corpus it reports four scenarios as impossible that today's planner
  solves for that reason (`../2026-12-planner-audit/results/corpus_run.txt`).
- **The tactics world is one generated family.** Its operators and goals are a guess at what an
  autobattler would ask. No numeric facts were used: range and cover are host-computed facts, and
  health was tried only as a counter of successor facts.
- **Three objectives at 400 positions are unsolved** in both directions, and so are goals that deliver
  two or three things backward and three things forward. Listing steps on demand was not built; the
  400-position run suggests it would remove about 120 ms per call and leave the cost per state.
- **The bundle's changes were measured together more than apart.** The table in section 3 separates
  the estimate from the queue order. Dropping unreachable nodes was added with the estimate and was
  not measured separately.
- **An early reading was wrong and is corrected here.** The audit's widening variant appeared to cost
  about 2,600 nodes per pair. That was the size of its first pass, not the cost of revisiting.

## 9. What this led to

Two proposals cite this report. Neither is accepted, and both make reproducing these numbers in the
repository a condition of acceptance.

- [ADR-0016](../../adr/0016-planning-strategies.md) proposes that the host choose the search for
  each call, with forward progression and backward regression as the two directions.
- [ADR-0017](../../adr/0017-trusted-model-declarations.md) proposes one kind of declaration in a
  model, a limit of the form "at most k facts per key", which the planner trusts.

Two observations bear on how a second search would fit the code. Each port already plans through one
function, `plan(state, schemas, goal, options)`, so a strategy can be a value in the options. The
failure diagnostics and the search observer's events are named for the backward search (the closest
goal set, a condition selected, a candidate rejected) and have no forward meaning yet.
