# PlanT regressive planner: adversarial soundness and invariance audit

Status: FINAL (2026-12-25). Planner under test: the Rust port, a copy of `rust/` at main 09ee858 in
`sound/rust`. Every baseline number below was produced by binaries built from a `planner.rs`
byte-identical to the repository's (sha256 93000b6f...; `sound/logs/baseline-hashes.txt`,
`sound/logs/p2-probe-hashes.txt`). The repository itself was not modified.

Paths that begin `sound/` are relative to the original scratch folder; in this repository `sound/` is `harness/soundness/` (with `sound/bin/` renamed `scripts/`, and the built binaries not kept), and `sound/rust` is rebuilt from `harness/soundness/fault-injection.patch` and the test files beside it (see [README.md](README.md)).

## 1. Verdict

1. **No invalid plan was found, and none of the written arguments (a)-(f) has a soundness hole.**
   173,736 returned plans from 239,970 planner runs over 119,985 generated worlds were each replayed
   by an independent checker: 0 rejected, 0 panics, including 20,000 runs in a debug build where the
   rule-4 `debug_assert!` is live.
2. The attack had teeth: seven of eight injected faults, each removing one rule the arguments rely
   on, produced invalid plans that the same checker caught on the same seeds (section 4). The eighth
   (no standardize-apart) produced none, which is what the invariant in section 3 predicts.
3. **Goal-order invariance held**: 95,600 permuted runs over 3,155 worlds, 0 differences.
4. **One real defect class surfaced, and it is about resources, not soundness: nothing bounds the
   memory or duration of a plan call except `timeout`.** A 2-operator, 4-fact world with the default
   `max_iterations` exceeds 2 GiB (section 6). This is what exhausted the machine during the audit.
5. The answer depends on names: consistently renaming predicates or constants changed
   success/failure in 29 and 9 of 4,000 worlds (section 7). With no candidate ordering the Rust port
   also depends on `HashSet` iteration order (section 8).
6. One written argument, (b), is incomplete as worded. Its conclusion follows from the invariant in
   section 3, but no run isolated the protected-condition case on its own (section 5).

## 2. What was attacked, and how

Harness, all under `sound/rust/crates/plant-planner/tests/`:

| File | Purpose |
|---|---|
| `audit_common/mod.rs` | Own world model and text format, own seeded generator, own plan checker `check_plan`, minimizer |
| `audit_common/worlds.rs` | Directed worlds for arguments (a), (b), (d), (e), (f) and other bait |
| `audit_sweep.rs` | `soundness_sweep`, `goal_order_invariance_sweep`, `hash_order_dependence_probe`, `renaming_dependence_probe`, `memory_probe`, `branching_probe`, oracle self-tests |
| `audit_directed.rs` | Directed attacks (8 tests) |
| `audit_mutants.rs` | Fault injection (`mutants_are_caught`, `collapse_ablation_changes_no_plan`) |
| `audit_unify.rs` | Unifier properties against brute-force grounding |

Nothing was taken from `tests/differential_fuzz.rs` or from `Plan::validate`.

**The checker.** For each step it finds the schema by name and arity, binds parameters to the
reported arguments, recovers non-parameter variables by matching the schema's own precondition
patterns against the reported preconditions, and requires the reported add and delete lists to be
exactly that instance. It then checks the preconditions on its own `BTreeSet` state, applies
`(state − deletes) ∪ adds`, checks the step cost against the schema's cost, and at the end checks
that one binding of the goal's variables satisfies every goal condition, that the total cost is the
sum of the step costs, and that the plan is within `maxPlanLength`. Self-tests show it rejects an
unmet precondition, an unmet goal with inconsistent variable binding, a fabricated add list, an
omitted delete, a non-instance precondition, a wrong step cost, a wrong total and an unknown schema.

**The generator** (`generate(seed)`), biased to what the existing fuzz under-covers: 2-6 constants,
arity 0-3, repeated variables in one fact (`p(?x,?x)`), deletes that copy an add effect, copy a
precondition, or are merely unifiable with one, precondition-only variables in delete lists, goal
variables that reuse schema variable names, shared existential goal variables, duplicate goal
conditions, lifted copies that become identical only after binding, costs 0 to 3 including computed
costs, `maxPlanLength` 8-10. Half the worlds are staged "chain" domains whose goals come from a
forward random walk, which is what yields long plans and several instances of one schema.

**Counts** (`sound/logs/sound-*.log`, `p2-validator-crosscheck.log`; default options and
`branch_over_tied_conditions` for every world; no candidate ordering):

| Sweep | Worlds | Runs | Plans returned | Rejected by checker | Panics |
|---|---|---|---|---|---|
| Release, seeds 0-99,999, `maxIterations` 1,500 | 99,985 | 199,970 | 144,951 | 0 | 0 |
| Debug (assertions live), seeds 100,000-109,999, 1,500 | 10,000 | 20,000 | 14,504 | 0 | 0 |
| Release, seeds 200,000-209,999, 1,000 | 10,000 | 20,000 | 14,281 | 0 | 0 |

The third row ran on the scratch build that contains the fault-injection switch, switched off, and
also compared the repository's `Plan::validate` and `Plan::simulate` with the checker: 0
disagreements on 14,281 plans. 15 seeds of the first row were skipped after memory kills (section 6).

Release-sweep plan lengths: 0 steps 2,068; 1: 62,604; 2: 42,344; 3: 20,527; 4: 9,615; 5: 4,378;
6: 2,121; 7: 807; 8: 376; 9: 90; 10: 21. Failures: `SearchExhausted` 27,445,
`IterationLimitReached` 16,860, `UngroundPlanStep` 10,714.

Features present in the 144,951 returned release plans: two or more instances of one schema 34,137;
a step whose schema has a precondition-only variable 74,721, in its delete list 49,648; a step that
deletes and re-adds the same fact 63,501; a schema with a repeated variable in one fact 94,011; goal
with variables 78,647, shared across conditions 30,807; duplicate goal condition 22,691; six or more
steps 3,415.

## 3. The invariant the soundness of the search rests on

The six arguments are easier to judge against one statement than one at a time. For a search node
`n` with plan `P`, substitution `θ`, open set `O`, protected set `R` and pending nogoods `N`:

> **C(n).** For every ground substitution `σ` that extends `θ` and violates no nogood in `N`
> (`dσ ≠ nσ` for each pair), and every state `S` containing `Oσ ∪ Rσ`: `Pσ` executes from `S` and
> the goal holds afterwards under `σ`.
>
> **P(n).** Every protected condition is, under `θ`, a ground fact of the initial state.

C holds at the root (`P` empty, `O` the goal). A resolve child has the same `O ∪ R`, a larger `θ`,
and a nogood list that differs only by members no extension of `θ` can violate or that duplicate a
kept member, so C carries over. For a regress child through instance `o`: `S` contains `o`'s
preconditions, so `o` runs; the selected and discharged conditions are add effects of `o` under `σ`
and so hold afterwards whatever `o` deletes; every kept condition was probed against every delete of
`o`, and the outcome was "cannot unify" (never equal under any extension), "identical" (child not
created) or a nogood that is in `N` or equivalent to one that is. So the state after `o` contains
the parent's `Oσ ∪ Rσ`, and the parent's C finishes the argument.

At a solution `O` is empty, `P` is ground, P(n) gives `R ⊆` initial state, and rule 4 gives `N`
empty, so the initial state is such an `S`.

Assumptions this rests on, each of which a later change could break:

- Facts are flat, so unification without an occurs check is sound, complete and most general, and
  "does not unify" is permanent. Checked against brute force in `audit_unify.rs`: 200,000 cases
  (136,153 under a non-empty substitution, repeated variables included), all four properties hold,
  including that `shares_chain_with` is true exactly when the two facts are already identical.
- A branch's substitution only grows.
- Nogoods leave the list only when settled or equivalent to a kept one.
- Extraction requires parameters, preconditions, adds and deletes of every step to be ground.
- States are ground sets with `(state − deletes) ∪ adds`.

Freshness after standardize-apart is **not** among them. Sharing variables between instances only
restricts `σ`; each step is still an instance of its schema. Variable capture in this design loses
plans; it cannot make a returned plan invalid. Mutant M7 confirms it (section 4).

## 4. Fault injection: how sensitive the checker is

The scratch `planner.rs` carries a thread-local switch (`audit_set_mutation`, off by default; the
unmodified file is `sound/planner.rs.orig`, the patched one `sound/planner.rs.mut`). Each mutant
removes one rule. Release, seeds 0-7,999, 16,000 runs each, `maxIterations` 600
(`sound/logs/p2-mutants-release.log`, which also holds a minimized world per mutant):

| Mutant | Rule removed | Invalid plans caught | Directed worlds it breaks |
|---|---|---|---|
| M0 | none | 0 | none |
| M1 | forget a nogood when its needed fact is discharged | 173 | a/discharged |
| M2 | forget a nogood when its needed fact is the selected condition | 217 | a/selected, b/protected, b/protected-binding |
| M3 | do not probe protected conditions | 236 | f/0 |
| M4 | resolve does not check nogoods | 439 | 11 of 20 |
| M5 | a merely unifiable delete records no nogood | 623 | 11 of 20 |
| M6 | duplicate-dropping keyed on the needed fact only | 59 | none |
| M9 | a kept condition that unifies with an add effect is exempt from the probe | 14 | none |
| M7 | no standardize-apart | **0** (plans fall from 11,483 to 8,336) | none |

In the debug build (1,000 seeds, `p2-mutants-debug.log`) M4 returned no invalid plan at all: the
rule-4 assertion fired 103 times instead. That shows the assertion was live in the debug sweep of
section 2 and would have caught a leaked nogood. On every invalid plan the repository's own
`Plan::validate`/`simulate` agreed with the checker (0 disagreements in either direction).

Read this as: the checker sees faults at a rate of roughly 0.1% to 4% of runs on this generator. A
defect that needs a rarer conjunction than M9's (14 in 16,000) could have escaped 240,000 runs.

## 5. The written arguments

| | Claim | Verdict | Evidence |
|---|---|---|---|
| (a) | Nogoods whose needed fact is discharged are kept, so the constraint stays valid | Holds | C(n) needs the child's `σ` to respect the parent's `N`. Directed `a_nogood_survives_discharge_of_its_needed_fact`; M1 and M2 break it |
| (b) | Protected-condition discharge: "every step between `o` and the consumer of `c′` was prepended while `c′` was protected and was probed against it then" | **Conclusion holds by the invariant; the sentence is incomplete; the protected case was not isolated by a run** | See below. Directed `b_*` tests pass |
| (c) | A groundable solution carries no pending nogood | Holds | Both facts of a pending pair are ground at a groundable solution and the node's own construction checked them. 20,000 debug runs, 0 assertion failures; the assertion fires under M4 |
| (d) | Dropping duplicate nogoods changes no branch's outcome | Holds by argument; the rule itself was **not ablated** | Two nogoods whose facts walk to the same pair under `θ` stay equal under every extension. Directed `d_deduplicated_nogood_still_rejects`; the over-eager variant M6 is caught |
| (e) | The same-θ collapse never changes reachable plans | Holds | Two branches with walk-equal `θ` and the same discharged positions are the same node. Ablation: 14,453 comparable runs, 0 differences in outcome, plan or cost; node counts differ in 439 (`p2-collapse-release.log`) |
| (f) | A resolved condition is checked against every later-prepended step, including identical conditions | Holds | `open` and `protected` are position-indexed lists, never merged by value; kept entries are always probed. Directed `f_*`; M3 breaks it |

**On (b).** A step between `o` and the consumer may have been prepended while `c′` was still *open*,
before it was resolved. The sentence does not cover that step. The code does, because the probe made
at that time left a nogood that is carried through the resolve and through the discharge (C(n) does
not care whether a discharged condition was open or protected). `B_PROTECTED_DISCHARGE` in
`audit_common/worlds.rs` contains exactly that branch: `S(?z)` deletes `w(?z)` while `w(a)` is open,
`w(a)` is then resolved, then `O` deletes and re-adds it and removes it from `protected`, and only
then is `?z` bound. The planner returns the valid `O, S(b), F` on that world.

How far the runs support this: less than I intended. Mutant M1 (forget a nogood when its needed fact
is discharged, open or protected) does not break that world; M2 (needed fact is the selected
condition) does, returning the invalid `O, S(a), F`. So the plan that is returned comes from the
sibling branch in which `w(a)` is regressed through `O` directly, and the protected-discharge branch
is never the one that reaches a solution first. M1's 173 fuzz catches do not say how many involved a
protected rather than an open condition. The protected case therefore rests on the invariant
argument, on 173,736 valid plans, and on M1 as an undifferentiated check. The design text and
ADR-0009's 2026-11-04 amendment should say "open or protected" and name the carried nogood as what
closes the gap; that is a documentation fix.

Also noted on (c): the written argument lists "resolved against a ground fact or discharged by a
ground add" and omits the selected condition, which is ground for the same reason.

## 6. Resource finding: `maxIterations` does not bound memory or time

`maxIterations` counts nodes popped. A regress move enumerates the full product of discharge choices
over every open and protected condition and pushes each survivor; no bound is consulted inside one
expansion, and `timeout` is read only between pops.

Smallest reproducing world found (generator seed 8680; not minimized further):

```
Facts:     p0(b,a,a)  p0(c,a,c)  p1(b)  p1(c)
Operator:  S0(?x)        cost 1 (computed, constant)
             pre  p0(?x,a,?x)
             add  p1(c), p1(b), p0(b,c,c)
             del  p1(?x), p0(?x,c,?x)
Operator:  S1(?u,?x,?z)  cost 2.5
             pre  p1(?z), p1(?u), p1(b)
             add  p1(b), p0(c,?x,b)
             del  p0(c,?x,b)
Goal:      p0(c,?y,?y), p1(c), p0(c,a,?y)
Options:   branch_over_tied_conditions = true, max_iterations = 20,000 (the default),
           max_plan_length = 10, no timeout, no candidate ordering, default heuristic
```

| `max_iterations` | Result (release, unmodified planner) |
|---|---|
| 300 | 125,894 nodes pushed for 300 popped; one expansion pushed 2,903 children; peak RSS 127 MiB |
| 1,000 | 424,798 pushed; 436 MiB |
| 4,000 | `IterationLimitReached` after 5.3 s; 1,564 MiB |
| 20,000 (default) | killed by a 2 GiB memory cap |
| 20,000 with `timeout` 1 s | `TimeoutReached` after 1.14 s, 935 nodes, 413 MiB |

With default options the same world returns a 2-step plan after 40 nodes, so the option matters
here. It is not required in general: seed 52638 (5 operators, 9 facts, the single goal condition
`p0(e,d)`) with `branch_over_tied_conditions = false`, `max_iterations = 1,500` and
`max_plan_length = 10` is killed at 2 GiB on its own (`sound/logs/p2-memprobe-52638-b0-t0.log`).
Seed 41627 does the same with the option set.

Time: seed 62211 with the option set and `max_iterations = 1,500` had not returned after 7 minutes
at a steady 1.3 GiB, and again not after 200 s when run alone. With `timeout` 1 s it returned
`TimeoutReached` after 1.96 s (85 nodes), and 1.99 s (20 nodes) under default options: the timeout
is overrun by the length of the expansion in progress.

Reproduce (the binary is `sound/bin/probe-release-baseline`; run it through the `capped 2G` wrapper):

```
AUDIT_BASE=8680 AUDIT_BRANCH=1 AUDIT_ITERS=20000 <binary> --ignored --nocapture --exact memory_probe
AUDIT_BASE=8680 AUDIT_BRANCH=1 AUDIT_ITERS=300   <binary> --ignored --nocapture --exact branching_probe
AUDIT_BASE=52638 AUDIT_BRANCH=0 AUDIT_ITERS=1500 <binary> --ignored --nocapture --exact memory_probe
```

World text for 8680: `sound/findings/memory-seed8680.txt`. Kill log: `sound/logs/killed.txt`. In
100,000 seeds at `max_iterations = 1,500` with two threads under one 2 GiB cap, six chunk runs were
killed and one hung. 15 seeds were skipped as a result; that list holds both threads' current seed
at each kill, so it includes innocent ones. Probed alone: 41627 and 52638 exceed 2 GiB, 62211 hangs,
45280 and 57547 are harmless. The other ten were not probed alone.

Consequence for ADR-0002's claim that bounded exits are failure values: for memory there is no
bounded exit. A host that sets only `maxIterations` (the documented safety backstop) can be killed
by the operating system. The fix is a design question for the architect (a bound on pushes or on
live nodes, or lazy enumeration of discharge branches); it is not argued here.

## 7. Renaming finding: the answer depends on names

The canonical condition order compares functor names, constant values and variable names. A
consistent renaming does not change the planning problem but does change which tied condition is
selected. Probe: 4,000 worlds, default options, total candidate ordering, `max_iterations` 1,000
(`sound/logs/renameprobe-release-base0.log`):

| Renaming | Compared | Success/failure changed | Cost changed | Only nodes changed |
|---|---|---|---|---|
| Goal variables alpha-renamed | 2,334 | 0 | 0 | 119 |
| Predicates renamed everywhere (name order reversed) | 4,000 | 29 | 26 | 395 |
| Constants renamed everywhere (name order reversed) | 4,000 | 9 | 15 | 313 |

Smallest logged example (seed 253; no iteration limit involved on either side):

```
Facts:     p0(d,d)
Operator:  S0(?z,?x,?y) cost 2   pre p1(?y,?y)            add p0(?x,?z), p0(?y,?y)   del p1(?y,?y)
Operator:  S1(?z,?x)    cost 2   pre p0(?z,?y), p0(?z,?z) add p1(?z,?x)              del p0(?z,?x)
Operator:  S2(?x,?z)    cost 1   pre p0(?z,?z), p0(?x,d)  add p0(?z,?z)              del p0(?z,?z)
Goal:      p1(d,d), p1(d,e)
Options:   defaults, max_plan_length = 8, max_iterations = 1,000
Result:    plan S1(d,e), S1(d,d), cost 4, 7 nodes
```

Rename `d` to `w` and `e` to `v` everywhere (goal becomes `p1(w,w), p1(w,v)`): `SearchExhausted`
after 2 nodes. The only thing that changed is that `v` sorts before `w` where `d` sorted before `e`,
so the canonical tie-break picks the other goal condition. A predicate-renaming example with the
same shape (seed 492: `SearchExhausted` after 4 nodes becomes a cost-3 plan after 6) is in the log.

Two cautions. The flip counts include cases where one side hit the iteration limit. Renaming
constants also reorders the text-based candidate ordering this probe supplied, which can explain
node and cost changes but cannot turn `SearchExhausted` into a plan or back. This is the tie-break's
completeness boundary seen from another side, so it belongs with the completeness worker's material;
it is recorded here because "selection is a pure function of the open set, the state and the
schemas" is true only if names count as part of them.

## 8. Other dependence on things outside (state, schemas, goal, options)

- **`HashSet` iteration order (Rust).** `State::matches` enumerates a `std::collections::HashSet`
  when no candidate ordering is given, and each `State` gets its own random hasher. Rebuilding the
  same world's state six times gave a different plan or node count in 420 of 3,000 worlds, with 0
  changes of success/failure and 0 changes of cost at `max_iterations` 1,000. With a total candidate
  ordering: 0 of 3,000 (`sound/logs/hashprobe-release-base0.log`). ADR-0009 mentions "Rust's
  candidate order" in passing; the design's determinism wording does not.
- **The process-wide generation counter** (`plant-unification/src/rename.rs`) does not affect the
  search: the canonical order only compares generations of same-named variables, and mint order
  within one call is fixed. It does make rendered variables in observer events depend on process
  history.
- **Wall clock**, through `timeout`, by design.

## 9. Goal-order invariance and cost reporting

Goal order: 3,155 worlds with 2-4 goal conditions (duplicates and variables included), every
permutation, both option sets, once on a single `State` value with no ordering and once with a total
ordering: 95,600 permuted runs, 0 differences in success/failure, failure kind, ungrounded-step
report, plan, cost, nodes expanded, `closestGoalSet`, closest plan length, or the plan-length-pruned
flag (`sound/logs/goalorder-release-base*.log`).

Cost: in all 173,736 plans the total equals the sum of the step costs and each step cost equals its
schema's cost (static, or a computed constant in about 15% of schemas). The directed test
`cost_function_is_reported_under_final_bindings` uses a cost function that reads a goal variable and
confirms each step is charged its cost under the final binding. The search's own `g` uses the
estimate, as designed, so the first plan found need not be the cheapest under true costs.

Every step was a real grounding of its named schema. One thing to know: when a schema has a
precondition variable that is not a parameter, the step's name and arguments do not determine the
grounding. `G()` in `F_IDENTICAL_CONDITIONS[2]` deletes `p(b)` or `p(a)` depending on a variable
that appears only in the step's stored precondition list. The plan value is unambiguous; its
rendering `G()` is not.

## 10. Things tripped over that are out of scope

- **A consumable resource used twice is unsolvable under both option sets.** Facts `raw(a)`,
  `raw(b)`, `r`; `T(?x)` (pre `raw(?x)`, `r`; add `done(?x)`; del `r`); `Refill` (add `r`); goal
  `done(a), done(b)`. `T(a), Refill, T(b)` is valid; the planner returns `SearchExhausted` after 2
  nodes (3 with the option). This is the documented selection-commitment boundary
  (`MISC[4]` in `audit_common/worlds.rs`, pinned by `misc_bait_is_sound`).
- `UngroundPlanStep` where any constant would do: the minimized M1 world in
  `p2-mutants-release.log` has the valid plan `T3(e,c), T4(e), T3(e,f)` for any `c`, and the real
  planner reports `UngroundPlanStep`.
- From reading the code, not demonstrated by a run: `closestGoalSet` is stored without the node's
  substitution applied, so a condition can be reported with a variable the node had already bound.

## 11. What was not tested

- The .NET and TypeScript ports. Everything here is the Rust port; parity was not verified.
- Completeness and the tie-break proposal (another worker's scope).
- Searches at the default `max_iterations` of 20,000. Memory forced 600 to 1,500, so plans that need
  a longer search were never produced or checked. About 8,000 runs at 4,000 iterations before the
  restart also found nothing, but their log was lost.
- Removal of the nogood duplicate-dropping rule itself, and its "no `nodesExpanded` change" claim.
- A run in which a nogood kept across the discharge of a *protected* condition is the only thing
  preventing an invalid plan (section 5, on (b)).
- Constants other than strings (long, double, boolean); arity above 3; goals of more than 4
  conditions; plans longer than 10 steps; `maxPlanLength` unset.
- Custom heuristics, candidate orderings other than none and one total order, cancellation, and
  cost functions beyond constants and the one directed test.
- Search-observer events. In particular, which fact a `ViolatesConstraint` rejection names may
  depend on goal order, because the nogood list is built in positional order; this is a hypothesis.
- The `.plant` loader path; worlds were built through the Rust API.
- The ten skipped seeds not probed alone (section 6).

## 12. Reproducing

```
cd sound/rust
export CARGO_TARGET_DIR=/tmp/plant-audit-sound-target
C=$PWD/../../capped   # harness/capped
$C 2G cargo test --offline -p plant-planner --test audit_directed --test audit_unify -j 2
AUDIT_N=10000 AUDIT_THREADS=2 AUDIT_ITERS=1500 AUDIT_SKIP=$(paste -sd, ../logs/skip.txt) \
  $C 2G cargo test --offline --release -p plant-planner --test audit_sweep -j 2 -- --ignored --nocapture --exact soundness_sweep
AUDIT_N=8000 AUDIT_THREADS=2 AUDIT_ITERS=600 \
  $C 2G cargo test --offline --release -p plant-planner --test audit_mutants -j 2 -- --ignored --nocapture
```

The scratch `planner.rs` currently holds the fault-injection switch (off unless a test sets it). To
rebuild the exact baseline, copy `sound/planner.rs.orig` over it and remove the
`pub use planner::audit_set_mutation;` line from `src/lib.rs`; `audit_mutants.rs` will then not
compile, which is expected. `sound/bin/queue1.sh` and `queue2.sh` are the scripts that produced the
logs. Sweeps without a candidate ordering are not bit-reproducible in their node totals (section 8).
