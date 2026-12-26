# Planning strategies, December 2026

A set of measurements taken to decide whether the planner should offer more than one search, which
ones, and what a model should be allowed to declare. It compares today's backward search, a repaired
backward search and a forward search on the planner audit's six worlds, on a tactics world written for
a real-time autobattler, and on worlds with many objects. It was run between 2026-12-25 and
2026-12-26 against `main` at `5bf2fe7`. The `rust/` folder is the same there as at `09ee858`, the
commit the harness is built from.

This folder is a record of an investigation. It is not part of the design contract: nothing here is a
spec, an ADR or an approved change, and no planner code in the repository was changed to produce it.
[ADR-0016](../../adr/0016-planning-strategies.md) and
[ADR-0017](../../adr/0017-trusted-model-declarations.md) propose decisions that rest on these numbers.
Both are still proposals.

Start with [report.md](report.md).

## Files

| Path | What it is |
|---|---|
| [report.md](report.md) | What was measured, the results, and what they do not show |
| `worlds/` | The tactics worlds, each with a `.goals` pool |
| `worlds/rested/` | The tactics worlds with a rule that forbids two moves in a row |
| `worlds/hp/` | One tactics world with enemy health written as a counter |
| `worlds/scale/` | Worlds with many objects: trees, a warehouse, a two-handed warehouse, and the tactics map with things to pick up |
| `goals/` | The goal lists the runs used, one file per world, goals separated by `;` |
| `results/` | Raw output of the runs the report quotes |
| `harness/` | What is needed to rerun the experiments (see "Rebuilding the harness") |

The six worlds from the planner audit are not copied here. They are in
[`../2026-12-planner-audit/worlds/`](../2026-12-planner-audit/worlds/), and
[that folder's README](../2026-12-planner-audit/README.md) describes them.

## Worlds

**Tactics** (`worlds/tactics-*.plant`). One unit on a grid decides where to stand, which skill to use
and on whom. The host is assumed to compute the geometry before each call, so the planner sees it as
facts: `inRange(skill, position, target)` and `safe(position)`. The map is folded: one operator
`MoveTo(?from, ?to)` moves between any two positions in one step. The other operators are `Shoot`,
`Stab`, `Grenade`, `Reload`, `TakeCover` and `Heal`. Every move costs 2 in the files; the
distance-priced runs replace that cost through the cost callback. `harness/gen_tactics.py` generated
them with seed 1.

| World | Grid | Enemies | Facts |
|---|---|---|---|
| `tactics-s` | 3 x 2 | 2 | 45 |
| `tactics-m` | 4 x 4 | 3 | 114 |
| `tactics-l` | 6 x 6 | 4 | 191 |
| `tactics-xl` | 10 x 10 | 4 | 400 |
| `tactics-xxl` | 20 x 20 | 8 | 1,173 |

The goal lists for `m`, `l` and `xl` are every choice of one, two or three conditions from the world's
`.goals` pool: 41, 63 and 63 goals. The report calls a condition an objective.

**Variants of the tactics world.** `worlds/rested/` adds a `rested` fact that `MoveTo` uses up and
every other operator restores, so two moves cannot follow each other. `worlds/hp/tactics-m-hp` writes
each enemy's health as a counter with successor facts. `worlds/scale/tactics-xl-loot10` and `-loot40`
add 10 and 40 things to pick up that no goal mentions.

**Many objects** (`worlds/scale/`).

| World | What it models | Sizes |
|---|---|---|
| `trees-N` | An axe, N trees that are alike, logs and firewood | 10, 100, 300 |
| `warehouse-N` | A robot carries one thing at a time between six rooms holding N things | 10, 100, 300 |
| `twohands-N` | The same warehouse with a robot that has two hands | 20, 100 |

The trees, warehouse, loot and rested worlds were written by short throwaway scripts that are not
kept. The files are.

## Results by file

Every run went through `capped` with a hard memory cap of 2 to 4 GB. A run names its harness test in
the first column: `worlds` is the audit's world runner, `heur` the backward search with a chosen
estimate, and `fwd` the forward search. "Bundle" means `HEURS=hfast TIES=1 MODES=2`, the repaired
backward search the report describes. "Distance" means `DISTCOST=1 MOVEBASE=1`.

| Files | Test | Run |
|---|---|---|
| `run_tactics_sml.txt` | `worlds` | Tactics s, m, l, goals of one to three conditions, today's planner and the widening variant, `CAP=20000 TIMEOUT_MS=1000` |
| `run_tactics_hp.txt` | `worlds` | The health-counter world, goals of one or two conditions |
| `run_two_complete.txt`, `run_two_cap800.txt`, `run_two_cap20000.txt` | `worlds` | Tactics m and l, two conditions, always-revisit against the widening variant |
| `run_xl_complete.txt`, `run_l_k3_complete.txt` | `worlds` | Always-revisit on ten goals at xl, and on every goal at l |
| `run_six_tie0.txt`, `run_six_tie1.txt` | `worlds` | The six audit worlds, today's planner, always-revisit and widening, with the old and the new queue order. `run_six_tie0.txt` also holds the oracle's cheapest cost per goal |
| `run_heur_tactics-*_mode2.txt`, `_mode0.txt` | `heur` | Tactics, five estimates and both queue orders, with always-revisit (`mode2`) and with today's selection (`mode0`) |
| `run_heur_six_*.txt`, `summ_six.txt` | `heur` | The six audit worlds, `HEURS=count,hmaxj TIES=0,1 MODES=2 CAP=2000 TIMEOUT_MS=10000`, and the summary |
| `run_fast_tactics-*.txt` | `heur` | Tactics with flat costs, `HEURS=count,hfast TIES=0,1 MODES=2 CAP=20000 TIMEOUT_MS=2000` |
| `run_fast2000_six_*.txt`, `run_fast20000_six_*.txt` | `heur` | The six audit worlds with the bundle at 2,000 and at 20,000 nodes. `incomplete/` holds the two 20,000-node runs that did not finish |
| `run_inv2000_six_*.txt`, `run_inv_tactics-xl.txt` | `heur` | The bundle with declared limits: courier, keys and tactics-xl |
| `run_dist_base1_{once,again,ground}_tactics-*.txt` | `heur` | Distance-priced moves, backward, three ways of pricing (`harness/run_dist.sh 1 _base1`) |
| `run_dist_{once,again,ground}_tactics-*.txt` | `heur` | The same with `MOVEBASE=0`. The xl runs were killed by the memory cap |
| `run_dist_nochain_ground_tactics-*.txt` | `heur` | The `worlds/rested/` worlds, distance, priced again with the ground estimate |
| `run_dist_base1_ground_tactics-xxl.txt`, `-xl-loot*.txt` | `heur` | The same configuration on the 400-position map and the maps with pick-ups |
| `run_fwd_base1_tactics-*.txt`, `run_fwd_flat_tactics-*.txt` | `fwd` | Forward search on tactics, distance and flat costs, three estimates |
| `run_fwd_six_*.txt` | `fwd` | Forward search on the six audit worlds, `CAP=20000 TIMEOUT_MS=5000` |
| `run_fwd_base1p_*.txt` | `fwd` | Distance, with `PRUNE=1` |
| `run_fwd_base1pn_tactics-xxl.txt` | `fwd` | 400 positions, `PRUNE=1 NOCHAIN=MoveTo` |
| `run_fwd_sym_six_*.txt`, `run_fwd_base1ps_tactics-xl.txt`, `run_fwd_flatps_tactics-xl.txt` | `fwd` | `SYM=1 PRUNE=1`, to check that detection changes no cost |
| `run_scale_trees.txt`, `run_scale_trees_sym.txt` | `fwd`, `heur` | The trees worlds, forward and backward, then forward with `SYM=1` |
| `run_wh_{back,backinv,fwd,fwdsym}_warehouse-*.txt` | `heur`, `fwd` | The warehouse: backward, backward with limits, forward with `PRUNE=1`, forward with `PRUNE=1 SYM=1` |
| `run_th_{none,ones,two,both}_twohands-*.txt` | `heur` | The two-handed warehouse under four sets of limits (`CARD`) |

Some files were trimmed with `grep` and `cut` when they were written, so their lines are shorter than
the harness prints.

A result line looks like this:

```
HEUR <world> | <goal> | mode=M heur=H tie=T | cost=C nodes=N us=U valid=V h_us=Z [best=.. fwd_states=.. fwd_us=..]
FWDS <world> | <goal> | h=H | cost=C exp=E evals=V created=N us=U ground_us=G relax_us=R acts=A facts=F alts=L [classes=K/M]
```

`cost` is the plan's cost or `FAIL:<reason>`. `nodes` and `exp` count expansions and `us` is the
search time in microseconds. For the forward search `ground_us` is the time to list the ground steps
once per call, and is not in `us`. `best` is the cheapest cost by the naive oracle. `valid` is the
result of the plan's own `validate` against the initial facts.

## Harness switches

All switches are environment variables. Each test reads `WORLD` (a `.plant` file) and `GOALS` (goals
separated by `;`, conditions by `,`).

| Switch | Test | Meaning |
|---|---|---|
| `HEURS` | `heur` | Estimates to run, among them `count` (today's), `hmax`, `hadd`, `hmaxj`, `haddj` and `hfast`. `hfast` gives the same value as `hmaxj` and is the fast version |
| `TIES` | `heur` | Queue order among equal totals: `0` oldest first (today's), `1` nearest the goal first, then newest |
| `MODES` | `heur` | Condition selection: `0` today's, `2` always-revisit |
| `CAP`, `TIMEOUT_MS` | both | Expansion limit and time limit per goal |
| `DISTCOST`, `MOVEBASE` | both | Price `MoveTo` through the cost callback as `MOVEBASE` plus the distance between the cells |
| `REPRICE` | `heur` | Price every step again under each new node's bindings |
| `RELAXGROUND` | `heur` | The estimate asks the callback for the cost of every ground move |
| `FWD`, `FLIMIT` | `heur` | Add the naive oracle's cheapest cost as `best=` |
| `INV`, `MUTEX` | `heur` | Declared limits in the audit's form: `functor/arity/k` and `f:g` |
| `CARD` | `heur` | Declared limits as `k:functor/arity:key positions`, separated by `;` |
| `CHECK` | `heur` | Compare the three versions of the relaxation fact by fact |
| `HS` | `fwd` | Estimates to run: `blind`, `hmax`, `hadd` |
| `PRUNE` | `fwd` | Drop ground steps that cannot lead to the goal |
| `SYM` | `fwd` | Detect interchangeable objects and let only the first of each group act |
| `NOCHAIN` | `fwd` | Name an operator that is trusted never to need to follow itself |
| `SHOW` | both | Print the plan |

## Rebuilding the harness

The experiments ran in a scratch copy of `rust/`, outside the repository. It is rebuilt by extracting
`rust/` at `09ee858`, applying `harness/planner.patch` and copying the test files over it.

```
H=$PWD/docs/investigations/2026-12-planning-strategies/harness
mkdir -p ~/scratch/plant-strategies
git archive 09ee858 rust corpus fixtures | tar -x -C ~/scratch/plant-strategies
(cd ~/scratch/plant-strategies && git apply "$H/planner.patch")
cp -r "$H/rust/." ~/scratch/plant-strategies/rust/
(cd ~/scratch/plant-strategies/rust && cargo test --release --no-run -p plant-language --test heur --test worlds)
```

`harness/planner.patch` contains the planner audit's `harness/core/planner.patch` and adds to it. Do
not apply both. What it adds: the queue-order switch, dropping a node whose estimate says it is
unreachable, publishing a step's arguments around each cost call, pricing steps again, and the `CARD`
limit check. `harness/rust/crates/plant-language/tests/worlds.rs` is the audit's file with one line
added, which reads the queue-order switch. `heur.rs` is new and holds both the `heur` and the `fwd`
test, so run them with `--exact`.

For example, the forward search on the audit's courier world:

```
I=$PWD/docs/investigations
WORLD=$I/2026-12-planner-audit/worlds/courier.plant GOALS="$(cat $I/2026-12-planning-strategies/goals/courier.txt)" \
  $I/2026-12-planner-audit/harness/capped 2G <built heur binary> fwd --exact --nocapture
```

The summary scripts read `results/`: `summ_six.py results` (with `PREFIX=run_fast2000_six_` and so on
for the other six-world runs), `TAG=_base1 summ_dist.py`, `summ_fwd.py base1`, `summ_wh.py`, and
`summ_heur.py <file>`.

On 2026-12-26 the harness was rebuilt from this folder with those steps. The patched planner and
`heur.rs` came out byte for byte the same as the scratch sources, both tests compiled, and a sample
of runs was repeated against the worlds and goal lists in this folder:

| Run repeated | Result against the file in `results/` |
|---|---|
| Bundle, distance, ground estimate, tactics-l (63 goals) | Every cost and node count the same |
| Bundle with limits, warehouse-300 (11 goals) | Every cost and node count the same |
| Bundle with `CARD` limits, twohands-20 (10 goals) | Every cost and node count the same |
| Forward, six audit worlds (2,937 results) | Every `blind` and `hmax` cost the same. Two `hadd` costs differ. Expansion counts differ on 122 results in blocks, courier and keys |
| Forward, distance, tactics-l (189 results) | Every `blind` and `hmax` cost the same. Two `hadd` costs differ. Expansion counts differ on 181 results |
| Forward with detection and pruning, warehouse-300 (22 results) | Every solved goal has the same cost. Four goals that fail change between the expansion limit and the time limit |

The forward search's expansion counts are not reproducible. Three runs of the same binary on the
blocks and keys worlds gave different counts on 55 to 78 of about 500 results each time, with no cost
changed; the kitchen world gave the same counts every time. The cause was not isolated. The likely
one is that the spike lists the ground steps by iterating hash maps and the fact store, whose order
changes from process to process, so steps of equal value are tried in a different order each time.
The `blind` and `hmax` estimates return the cheapest cost whatever the order. `hadd` does not, so
its costs can change between runs.

The long runs were not repeated.

Things to know before running anything:

- **Cap the memory.** One backward search of 20,000 expansions can hold more than a gigabyte
  (`results/incomplete/`). Run every command through
  [`../2026-12-planner-audit/harness/capped`](../2026-12-planner-audit/harness/capped) and use two
  threads.
- The results were written while the harness was still changing, so an early file may lack columns
  that the final `heur.rs` prints.
- The patch and the tests are for experiments only. They use thread-local switches and skip the
  repository's lint and formatting rules. The forward search is about 300 lines inside a test file.
