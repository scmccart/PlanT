# Planner reproducibility audit: resolve-candidate order

Status: complete. Repository at main 09ee858, read-only; nothing in it was changed.
All experiments ran in scratch copies outside the repository; what is kept of them is under `harness/determinism/` (see "Reproducing").

## Verdict

The hypothesis holds, and it is the only cause found. When no candidate ordering is supplied, the
order in which a lifted condition's matching facts are tried is the iteration order of a hash set
whose hash is seeded per process (Rust and .NET) or the insertion order of the facts (TypeScript).
That order decides push order, sequence numbers and f-tie breaking, so it reaches the plan, the
node count and, under an iteration cap, success or failure.

The project already knew part of this. It is written down three times, as a property of Rust only,
and each time it was worked around in tests instead of fixed (see "What the contract says").
What was not known: node counts move too (the 2026-09-24 design says they were "identical across
every repeat run of the spike ... an observation ... not a proof"), success/failure can flip under
a cap, .NET has the same defect, and TypeScript disagrees with both.

## 1. Cause

`rust/crates/plant-fact-store/src/state.rs`

- line 55: `buckets: Arc<HashMap<FunctorKey, Arc<HashSet<GroundFact>>>>` — std `HashSet`, so
  `RandomState`, seeded per process and per set.
- lines 334-340, the `None` arm of `State::matches`: `bucket.iter().filter_map(...)` yields matches
  in hash order.
- lines 321-333, the `Some(ord)` arm: `bucket.iter().collect()` then a stable `sort_by`. Facts the
  host comparator ranks equal keep hash order, so a non-total host ordering is still not
  reproducible.

`rust/crates/plant-planner/src/planner.rs` line 783, `resolve_move`:
`for query_match in initial_state.matches(condition, &node.theta, options.candidate_ordering())`
pushes one child per match, in that order, each taking the next sequence number (line 820). The
heap breaks f-ties by sequence (lines 318-327), so hash order decides which equal-f node pops first.

Other hash-collection iteration I checked and ruled out as a second source:

| Site | Why it cannot reach the search |
|---|---|
| `planner.rs` 1274-1390 selection tables (`state_buckets`, `add_effect_buckets`, `needs`/`supplies`/`destroys`) | built by iteration but only read by key lookup, count and set-intersection size |
| `planner.rs` 390 `nogood_ledger: HashMap<u64, Vec<Nogood>>` | keyed by sequence number, get/insert/remove only |
| `planner.rs` 1647 `check_nogoods` `seen: HashSet` | membership only; output order is the input `Vec` order |
| `heuristics.rs` 36, `plan.rs` 264 | `matches(...).next().is_none()` — existence only |
| `goal.rs` 61 `is_satisfied_by` | returns the first satisfying substitution (order-dependent), but the planner (line 533) and `Plan::validate` only test `is_some()` |
| `substitution.rs` 258 `resolved_bindings` | map built for equality; result independent of key order |
| `schema_set.rs` | lookups and membership; schemas are iterated in registration order from a `Vec` |
| `state.rs` 374 state hash | XOR of per-fact hashes with the fixed-key `DefaultHasher::new()`; order-independent |

One more first-come-wins site is downstream of the same cause: `Search::consider`
(`planner.rs` 440) keeps the first node seen at the best `(h, f)`, so a failure's
`closest_goal_set` follows push order as well.

### Disproof attempts

All on the crafting family (`FAM=1 BASE=900001 N=10000`), single-threaded, separate processes.

| Experiment | Result |
|---|---|
| E1: unmodified binary, original harness, 8 runs | 7,083 rows; 3 seeds vary: 903477 (54/58), 904917 (43/44), 906242 (6/7). Cost never varies. |
| E2: scratch copy with the bucket sorted before enumeration (`PLANT_ORDER=sorted`), 8 runs | all 8 outputs byte-identical (one md5) |
| E3: full outcome per world (status, cost, nodes, steps), hash order, 16 runs, 9,832 worlds (no brute-force filter) | 2,347 worlds vary: 2,344 in plan steps only, 3 in node count; 0 in cost; 0 in success/failure |
| E3 sorted, 16 runs | all 16 outputs byte-identical |
| E4: one process, 12 controlled bucket orders (sorted, reversed, 10 keyed shuffles) | exactly the same sets: 2,347 vary, the same 3 seeds in node count, 0 cost, 0 status |

The scratch-only switch is an `audit_order` function appended to the scratch
`plant-fact-store/src/state.rs`; with `PLANT_ORDER` unset it leaves hash order alone. E4 reproducing
E3's sets exactly from bucket order alone is the evidence that nothing else contributes.

(Fresh-variable generation numbers such as `?x#1686360` also differ between runs in a failure's
`closest_goal_set`, because the generation counter is process-wide (`plant-unification/src/rename.rs`
line 20) and earlier worlds in the same process minted a different number of variables. That is an
artefact of a many-world harness, it is documented, and the figures above strip the numbers.)

### Smallest world found (shrunk from seed 906242)

`determ/worlds/min-nodes.plant`:

```
p0(b). p0(c). p2(a).

operator S0(?x) cost 1
    adds p2(?x).

operator S1(?x) cost 1
    needs p2(?x), p0(?x)
    adds p3(?x).

operator S2(?x) cost 1
    needs p2(?x)
    adds p4(?x).

?- p4(c), p3(?x).
```

Unmodified Rust, default options, 30 separate processes: `nodes=5` 17 times, `nodes=6` 13 times;
plan `S0(c); S2(c); S1(c)`, cost 3, every time. With the scratch switch: `p0(b)` before `p0(c)`
gives 6, the reverse gives 5.

### Does the plan differ? Yes, very often

`determ/worlds/min-plan.plant`: facts `has(a). has(b).`, `operator Use(?x) cost 1 needs has(?x) adds done.`,
goal `?- done.` Unmodified Rust, 30 processes: `Use(a)` 17 times, `Use(b)` 13 times.

In the crafting family 2,344 of the 4,474 solved worlds (52%) returned different steps across 16
runs. Cost was the same in every one of them.

In Rust it also happens inside one process: loading the same text 50 times and planning each
gave `Use(a)` 30 times and `Use(b)` 20 times, because every `HashSet` gets its own seed. Planning
the same `State` value 50 times is stable, which is all the existing determinism test
(`planner.rs` 2056, `identical_inputs_produce_identical_plans_across_two_runs`) checks.

### Can success/failure differ under a cap? Yes

`min-nodes.plant` with `maxIterations = 5`, unmodified Rust, 30 processes:
18 × `ok cost=3 nodes=5`, 12 × `FAIL IterationLimitReached nodes=5`.
(The first 40-run series gave 23 / 17.)

Without a cap I found no world where success/failure or cost moved: 0 of 9,832 crafting worlds
over 12 controlled orders, and 0 of 6,052 worlds of the generic fuzz family (seeds 1..10000) over
10 separate hash-ordered runs. In that family 119 worlds varied in steps and one (seed 7188) in node
count; 10 sorted runs were identical.

## 2. What the contract says

"Store order" is used once and defined nowhere.

- `docs/designs/planner.md`, "Push order", step 2: "**Resolve**: for each candidate fact from the
  store, in store order, compute θ′." The same section says "A pinned node count depends on the
  sequence numbers that break `f`-ties, which are assigned at push time" and "Every implementation
  agrees on this order for every corpus scenario carrying `nodesExpanded`."
- `docs/designs/planner.md`, "Candidate ordering" bullet: "the store yields matching facts in
  host-controllable order (e.g., nearest-first)". Nothing about the order when the host supplies none.
- `openspec/specs/fact-store/spec.md`, "Candidate ordering is host-controlled and result-neutral":
  "ordering SHALL affect only enumeration order, never the set of results." No default order.
- Code comments say "unspecified": `state.rs` 276 "Every fact in this state, in unspecified order",
  the same in `State.cs` 156 and `state.ts` 152.

Determinism is promised, in these places:

- `openspec/specs/rust-implementation/spec.md` line 60: "Scenario: Determinism — WHEN the same
  problem is planned twice THEN the two results are identical". False for Rust as soon as the
  problem is built twice (shown above).
- `openspec/specs/typescript-implementation/spec.md` line 70: "WHEN the same inputs are planned
  twice THEN the results are identical".
- `openspec/specs/regressive-planning/spec.md` line 238: "the planner SHALL specify the order in
  which search nodes receive sequence numbers so that ties on cost are decided identically in every
  implementation." Resolve children are the one place where it does not.
- `openspec/specs/search-observation/spec.md` line 119: "For the same problem, options, and
  candidate ordering, every implementation SHALL deliver the same events in the same order". With
  no candidate ordering this is false.
- `openspec/specs/regressive-planning/spec.md` line 153: goal order must not change the plan. The
  same care was never applied to fact order.

Where the project recorded the gap and stepped around it:

- `openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/design.md`,
  Non-Goals: "Rust's fact store enumerates each functor bucket in `HashSet` order, so equal-cost
  plans vary between runs ... Node counts were identical across every repeat run of the spike, but
  that is an observation over a handful of runs, not a proof ... Stable default enumeration is
  follow-up scope." No later change took that follow-up.
- `corpus/FORMAT.md`, "Optional node-count pin": "Rust's default candidate enumeration is
  hash-ordered, so a node count could depend on candidate order and pass or fail by luck", hence
  the eleven-ordering check. "Non-goals": "an ordering-sensitive scenario is a bug in the scenario".
- `fixtures/search-trace/README.md` step 3: plan "using the canonical order, ascending ... Without
  it the order of stored facts is unspecified, and in Rust it varies between runs."
- `openspec/specs/scenario-corpus/spec.md` line 38: "Requirement: Nondeterminism is tolerated".

## 3. The other ports

Same two `.plant` files, loaded with each port's own loader and planned with default options.
`-swapped` is the same fact set written in the other order.

| World | Rust (30 processes) | .NET (30 processes) | TypeScript (10 processes) |
|---|---|---|---|
| `min-nodes` | 5 nodes ×17, 6 ×13 | 5 ×17, 6 ×13 | 6, always |
| `min-nodes-swapped` | 5 ×21, 6 ×9 | 5 ×9, 6 ×21 | 5, always |
| `min-plan` | `Use(a)` ×17, `Use(b)` ×13 | `Use(a)` ×11, `Use(b)` ×19 | `Use(a)`, always |
| `min-plan-swapped` | `Use(a)` ×13, `Use(b)` ×17 | `Use(a)` ×17, `Use(b)` ×13 | `Use(b)`, always |
| `min-nodes`, `maxIterations=5` | ok ×18, IterationLimitReached ×12 | ok ×15, IterationLimitReached ×15 | IterationLimitReached, always (swapped: ok, always) |

- **.NET has the same defect.** `dotnet/src/PlanT/States/State.cs` line 36 holds
  `ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>>`; line 237
  `ordering is null ? bucket : bucket.Order(ordering)` enumerates the set directly.
  `ImmutableHashSet` enumerates by hash code, and `Fact.GetHashCode` (`Terms/Fact.cs` 96) feeds the
  functor string and the record-typed constants into `System.HashCode`, which .NET seeds per
  process. `Order` is a stable sort, so comparator ties leak hash order here too. Unlike Rust, one
  .NET process is consistent with itself.
  Run with SDK 10.0.405 on a scratch copy without `global.json`: the pinned 10.0.114 is not installed.
- **TypeScript is reproducible but order-sensitive.** `typescript/src/fact_store/state.ts` keeps
  each bucket as a `Map` (line 7) and `matches` iterates `bucket.values()` (line 180): insertion
  order. Two states that `equals` calls equal plan differently, and the cap result flips with the
  order the facts were written in. `apply` appends re-added facts at the end, so a derived state's
  order also depends on its history.
- **The ports can disagree with each other** on `nodesExpanded`, on the plan, and under a cap on
  success, for any world where a lifted condition matches several stored facts and no ordering is
  supplied. The table shows all three.

## 4. Why the corpus does not flake

The corpus is safe by construction of its expectations, not because the situation is absent.
I planned every corpus scenario under 42 controlled bucket orders in the scratch Rust copy
(`runs/E6_corpus_orders.txt`):

- 48 scenarios call the planner. 7 have a resolve with two or more candidates, and in all 7 the
  returned steps change with bucket order: `Bindings/existential-goal`, `Bindings/two-phase-cost`,
  `Domains/firewood-basic`, `Domains/firewood-choice`, `Domains/survival-agent` (42 different plans
  in 42 orders), `Domains/woodcutter-three-condition-default` (16),
  `Soundness/clobber-prune-survives-step-reuse` (16).
- None of the 7 asserts `steps`. Each asserts `length`, `totalCost` and `nodesExpanded`, and those
  were identical under all 42 orders.
- The 22 scenarios that do assert `steps` have a resolve fan-out of at most 1, so there is nothing
  to reorder.
- `nodesExpanded` pins are additionally checked under eleven orderings by every runner, so a pin
  that depended on order fails when it is authored. That check passes a total comparator, which is
  why it never exercises the hash order itself.
- The search-trace fixtures always plan under the canonical order.

Attempts to make it flake, all negative:

| Run | Result |
|---|---|
| Rust corpus runner, scratch switch at hash, sorted, reversed and 40 keyed shuffles | 55/55 passed in all 43 |
| Rust corpus runner, unmodified, 40 separate processes | 55/55 passed in all 40 |
| .NET `PlanT.ScenarioTests`, scratch copy of unmodified sources, 20 separate processes | 148/148 passed in all 20 |

No scenario is exposed today. TypeScript was not repeated: its order is fixed by the JSON file.

What this leaves unprotected: no test in any port plans the same problem in two processes, or
builds the same state twice, and compares the results. The corpus cannot catch the defect; its
expectations were chosen so that it would not.

## 5. Fix options

A canonical order over ground facts already exists in the contract ("The Canonical Condition Order"
in `docs/designs/planner.md`), is implemented in all three planners (`compare_conditions` in Rust)
and in all three corpus runners. Options 1 and 2 reuse it.

| Option | What changes | For | Against |
|---|---|---|---|
| 1. Planner sorts resolve candidates canonically (recommended first step) | In `resolve_move` of each port: collect the matches, order by host comparator if any, then by canonical order. "Push order" step 2 says "in host order, ties and the no-ordering case in canonical order". | Smallest change: three functions, no store change, no layering move. Costs nothing when fan-out is 1, and the resolve loop already consumes every match. Makes the plan a function of the fact set, the same in every port. Also fixes comparator ties. | `State.matches`, `State.facts` and `Goal.is_satisfied_by`'s first substitution stay unspecified for hosts; say so in the fact-store spec. |
| 2. Store order is defined as canonical order | Buckets enumerate in canonical order (sorted bucket, or sort on query). The ground-fact comparison moves from the planner into the fact store. | The whole public surface becomes reproducible; "store order" gets a definition. | Touches the data structure in three ports and the benchmark budgets. Sorting per query is O(k log k) and defeats lazy first-match unless buckets are kept sorted. |
| 3. Store order is defined as insertion order | Rust and .NET move to insertion-ordered buckets, as TypeScript has now. | Reads like Prolog clause order; a `.plant` author controls it by writing order. | Two states that compare equal plan differently (TypeScript today: 5 vs 6 nodes, cap flip). Order after delete and re-add must be specified. `StateSerializer` writes facts sorted, so a save and load changes the plan. .NET has no immutable insertion-ordered set. |
| 4. Fixed hasher in Rust | `HashSet` with a fixed-key hasher. | One line. | Order is arbitrary, differs from .NET and TypeScript, and .NET has no equivalent switch. Fixes one port's symptom only. |
| 5. Document it and withdraw the promises | Reword the determinism scenarios and the observer requirement. | No code. | Leaves a cap-dependent success/failure flip in two ports and a cross-port disagreement in all three. |

Sorting only when a bucket has more than one match is not a separate option: it is how option 1
or 2 would be implemented.

Effect of option 1 or 2 on existing pins, from the runs above: every `nodesExpanded` pin already
holds under canonical ascending (it is ordering 2 of the eleven), the 22 `steps` scenarios have no
multi-candidate resolve, and the trace fixtures were recorded under canonical ascending. So no
corpus or fixture expectation should move. The scratch switch's `sorted` mode (by rendered text, not
the canonical comparator) passed the whole corpus; the canonical comparator itself was exercised
only through the runner's own ordering 2.

Tests worth adding with any fix: the two worlds in `determ/worlds/` as corpus scenarios with exact
`steps` and `nodesExpanded`, each alongside its `-swapped` twin expecting the same result, and one
with `maxIterations: 5`. They fail today in all three ports (Rust and .NET intermittently,
TypeScript on the twin).

## Reproducing

Paths here are relative to `harness/determinism/`. The scratch copies of the ports are not kept; [README.md](README.md) says how to rebuild them from the patch and test files.

- `worlds/*.plant` — the two minimal worlds and their fact-order twins.
- `runs/rust_plant.sh <file> <n>`, `runs/dotnet_plant.sh`, `runs/ts_plant.sh` — plan one `.plant`
  file `n` times in separate processes with unmodified port code and tally the outcomes
  (`MAXIT=5` adds the cap).
- `rust/` — scratch Rust copy with the `PLANT_ORDER` switch (`hash`, `sorted`, `rev`, `shuffle:<n>`)
  and the harness tests `rows`, `scan`, `shrinkn` in `crates/plant-planner/tests/compare.rs`, plus
  `tests/corpus_determ.rs`.
- `rust-pristine/` — untouched copy of `rust/` plus two test files; built into
  `/tmp/plant-audit-determ-target-pristine`. It needs its own target directory: Cargo treats two
  copies of one workspace as the same units, and in a shared directory it reused the patched build.
- `dotnet/` — copy of `dotnet/src/PlanT` and `tests/PlanT.ScenarioTests`, plus `harness/` (only `harness/` is kept here).
- `ts/run.ts` — imports `typescript/src/mod.ts` from the repository, read-only.
- `runs/E1..E6*` — raw outputs behind every figure here. Only `E4`, `E5` and `E6` are kept in the repository; the `E1` to `E3` per-process dumps (about 40 MB) are not, and the commands above regenerate them. `E3_hash_f0_11.txt` is truncated (the run
  was killed) and is not used; the generic-family figures use the 10 complete runs.

Not done: the pinned .NET SDK (10.0.114) and a pinned-SDK build; a search for a world whose cost
or uncapped success depends on order beyond the two generated families.
