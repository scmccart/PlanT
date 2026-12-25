# Planner audit, December 2026

An adversarial audit of the regressive planner: how its search rules accumulated, whether the plans it
returns are valid, how many reachable goals it finds, and whether its results are reproducible. It was
run against `main` at `09ee858` between 2026-12-24 and 2026-12-25.

This folder is a record of an investigation. It is not part of the design contract: nothing here is a
spec, an ADR or an approved change, and no planner code in the repository was changed to produce it.
The recommendations in `report.md` are proposals that still need the OpenSpec flow.

Start with [report.md](report.md).

## Files

| Path | What it is |
|---|---|
| [report.md](report.md) | The verdict, the evidence behind it and the recommended plan |
| [history.md](history.md) | How the search rules were added, change by change, with what each one cited as its reason |
| [soundness.md](soundness.md) | The attack on plan validity: 173,736 plans checked, fault injection, the resource-limit defect |
| [determinism.md](determinism.md) | Why the same input can return different steps, or succeed and fail, between runs |
| [modelling.md](modelling.md) | A later measurement: the courier world written four ways, in `modelling/`, and how much each model changes the solve rate |
| `worlds/` | Six hand-written worlds, each with a `.goals` pool (see "World types") |
| `examples/` | Four small `.plant` files with a goal each: three that fail today and the proposal's known loss |
| `results/` | Raw output of the runs the report quotes |
| `harness/` | What is needed to rerun the experiments (see "Rebuilding the harness") |

`results/` by file:

| File | Run |
|---|---|
| `run1.txt` | Generated worlds, fresh seeds from 2,000,001, node limit 20,000 |
| `run2_bound.txt` | Generated worlds with every operator parameter bound by a precondition, 12,000 seeds |
| `worlds_a.txt`, `worlds_b.txt`, `worlds_c.txt` | The six hand-written worlds, every goal of one to three conditions |
| `worlds_courier_inv.txt` | The courier world with exclusive facts declared, and the forward search |
| `pins.txt`, `corpus_run.txt` | The corpus scenarios that pin the completeness boundary, and the whole corpus |

## World types

Four kinds of world were used. The report's solve-rate tables keep them apart because they give very
different answers.

**Hand-written worlds** (`worlds/`). Each was written to look like a domain a host would write. Every
goal of one to three conditions drawn from the world's `.goals` pool was planned and compared with an
exhaustive forward search of the reachable states.

| World | What it models | What makes it hard for the search |
|---|---|---|
| `lumberjack` | Trees are chopped into logs, then firewood or planks; a fire toasts bread. It is the visualizer's world. | Consumable chains with a reusable tool (the axe) and two ways to light a fire |
| `kitchen` | One pan and one stove. Ingredients are used up and the pan gets dirty. | A reusable resource that must be restored (wash the pan) and a toggle (stove on, stove off) |
| `smith` | A forge. Ore and coal are used up; the hammer is borrowed from a rack and may have to go back. | Borrow-and-return, and one ingot that two different products compete for |
| `blocks` | Three blocks and one hand, starting with `c` on `a`. | Goals that undo each other, the classic interacting-subgoal case |
| `courier` | A robot carries one thing at a time between four rooms. | Movement: `at(robot, ?p)` holds for exactly one room, and the search cannot tell |
| `keys` | A key in the study opens the vault, which holds a gem. | Movement plus a locked door, so a fetch has to finish before the real errand starts |

The first four are resource worlds (make, use up, restore). The last two are movement worlds
(go, carry, return), and they are where the planner does worst: 8 of 80 and 8 of 94 solvable goals
found today.

**Generated worlds.** Two random generators, taken from the earlier `look-ahead-tie-break`
investigation, each checked against a brute-force oracle. They are the functions `generate` and
`craft` in `harness/core/rust/crates/plant-planner/tests/audit.rs` (copied from that investigation's
`compare.rs`, which is kept beside it).

| Family | `FAM` | What it generates |
|---|---|---|
| General | `0` | Random operators over a small set of predicates and constants, with no built-in structure |
| Crafting chain | `1` | Operators that turn inputs into outputs and use the inputs up, so goals need multi-step chains |

`BOUND=1` keeps only worlds where a precondition binds every operator parameter. That removes the
worlds whose plans cannot be made ground (ADR-0005), which the oracle cannot judge. The soundness
sweep has its own generator, in `harness/soundness/rust/crates/plant-planner/tests/audit_common/worlds.rs`.

**The scenario corpus.** The 46 scenarios under `corpus/` that could be converted to `.plant` text,
used to check that a variant still solves what is solved today and to measure the scenarios that pin
the completeness boundary. The converted files are not kept here; they were produced from `corpus/`
by a throwaway script.

**Minimal worlds** (`harness/determinism/worlds/`). Two worlds of a few facts each, with a twin whose
facts are written in the other order. They are the smallest inputs found whose returned steps or node
count change between runs.

## Rebuilding the harness

The experiments ran in scratch copies of `rust/`, outside the repository. The copies are not kept.
Each is rebuilt by extracting `rust/` at `09ee858` somewhere else, applying one patch, and copying
the test files over it. The folders under `harness/` mirror the paths the files go to.

| Folder | Patch | Adds |
|---|---|---|
| `harness/core/` | `planner.patch` | The tie-break rule switch from the earlier investigation, plus this audit's variants: revisit-selection, the widening schedules, the transposition table and the exclusive-fact check. Tests `audit.rs`, `compare.rs`, `worlds.rs`. |
| `harness/soundness/` | `fault-injection.patch` | A switch that plants one of eight faults in the planner, off by default. Tests `audit_*.rs` and `audit_common/`. |
| `harness/determinism/` | `order-switch.patch` | A `PLANT_ORDER` switch in the fact store (`hash`, `sorted`, `rev`, `shuffle:<n>`). Tests under `rust/`; the files under `rust-pristine/` go into an unpatched copy. |

`harness/core/planner-handoff-only.patch` is the part of `planner.patch` that came from the earlier
investigation, for reading the two apart. Do not apply both.

For example, for the core harness:

```
H=$PWD/docs/investigations/2026-12-planner-audit/harness
mkdir -p ~/scratch/plant-audit-core
git archive 09ee858 rust corpus fixtures | tar -x -C ~/scratch/plant-audit-core
(cd ~/scratch/plant-audit-core && git apply "$H/core/planner.patch")
cp -r "$H/core/rust/." ~/scratch/plant-audit-core/rust/
```

Use `git archive`, not `cp -r rust`: a copy drags the `target/` build directory along. All three
patches were checked this way: each applies to `09ee858` and reproduces the scratch sources byte for
byte.

On 2026-12-25 all three harnesses, and the unpatched copy that takes `rust-pristine/`, were rebuilt
from this folder with those steps. Every test file compiled, and one check per harness was rerun
under a 4 GB cap:

| Harness | Check rerun | Against | Result |
|---|---|---|---|
| core | `pins` in `worlds.rs` | `results/pins.txt` | All 13 rows agree on the six recorded columns, except two cells of `fetch-and-return`. Both end at the wall-clock limit in each run, so only their node counts differ (12,595 against 12,485, and 11,713 against 11,437). |
| soundness | `audit_directed`, and `audit_unify` with 200,000 cases | `harness/soundness/logs/p2-directed-release.log` | The same 8 tests pass and 2 are ignored; `audit_unify` passes. |
| determinism | `corpus_under_bucket_orders` in `corpus_determ.rs` | `harness/determinism/runs/E6_corpus_orders.txt` | All 48 scenarios agree on status, cost, nodes expanded, and whether the result is stable or varies. For three scenarios that vary, the number of distinct plans seen differs between the runs. |

The long sweeps behind the report's solve-rate and soundness totals were not rerun.

Things to know before running anything:

- **Cap the memory.** Some variants hold over 1 GB per call, and the unmodified planner can exceed
  2 GB on some generated worlds (`soundness.md` section 6). An uncapped parallel sweep exhausted a
  workstation's memory during this audit. Run every command through `harness/capped <limit>`, which
  puts it in a cgroup with a hard cap and no swap, and use two threads.
- The scripts under `harness/soundness/scripts/` and `harness/determinism/runs/` are the ones that produced
  the logs. They expect `$AUDIT` to be the scratch folder, with `sound/` and `determ/` inside it, and
  `ts/run.ts` needs `<repo>` replaced with the path to this repository.
- `soundness.md` refers to paths under `sound/`. In this folder that is `harness/soundness/`, and its `sound/bin/` is `harness/soundness/scripts/`.
- Not kept: the built binaries, the per-process dumps `E1` to `E3` of the determinism runs (about
  40 MB, regenerated by the commands in `determinism.md`), and the converted corpus.
- The patches are for experiments only. They use thread-local switches and skip the repository's
  lint and formatting rules.
