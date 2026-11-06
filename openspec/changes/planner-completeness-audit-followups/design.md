# Design: Planner Completeness Audit Follow-ups

See [proposal.md](proposal.md) for motivation and the two defects (F1, F2); see the spec deltas
under [specs/](specs/) for the required behavior. This document settles how the rules change,
why this shape over the alternatives, and what it costs.

## Context

- The discharge walk (planner.md "Step Reuse") visits the remaining open conditions in canonical
  order carrying a substitution. For each condition and each add effect of the standardized-apart
  instance that unifies with it: a match that adds no bindings (a *free* match) is discharged with
  no fork; a match that adds bindings forks into a discharged branch and a not-discharged branch;
  effects that yield the same substitution for one condition collapse to one branch. All three
  ports enumerate the free branch first, then the binding forks in add-list order, then (only when
  there was no free match) the not-discharged branch. The design never stated that last position.
- The clobber probe (planner.md "The Clobber Check" rule 1) runs over
  `(open − selected − discharged) ∪ protected` under the post-discharge substitution: identical
  → prune, unifiable → record a nogood, otherwise nothing. Protected conditions are ground (they
  were unified with initial-state facts).
- ADR-0005: a solution node is skipped as unground when any step parameter, precondition, add, or
  delete still resolves to a variable. The planner never invents a constant.
- The regression invariant the audit confirmed (logician report, Q1): with plan `P` in execution
  order and the new instance `o` prepended, every kept open condition and every protected
  condition must hold in the state immediately after `o`; a discharged condition is supplied by
  `o` itself and so needs no probe. Pruning on identical is sound for both sets.
- Push order is part of the cross-language contract because `nodesExpanded` pins break ties on
  `f` by sequence number; children that are pushed but never popped still consume a sequence
  number (planner.md "Push order").
- Nogoods already survive the discharge of their `needed` condition: once `Nogood(d, n)` is
  recorded, the step owning `d` executes after `o` and before `n`'s consumer whatever happens
  earlier in the plan, so the constraint stays valid (logician report, Q4).

## Goals / Non-Goals

**Goals:**
- Every plan reachable before ADR-0008 is reachable again (F1), and a step that re-adds what it
  deletes is never pruned for doing so, whether the condition is open or protected and whether the
  add is ground or binds a variable (F2).
- One rule for discharge, stated once: every match is a fork. No special case for free matches,
  none for protected conditions.
- Push order fully specified, so the moved `nodesExpanded` pins are portable across ports.
- No soundness change. The differential fuzz keeps asserting zero unsound plans.

**Non-Goals:**
- Lifting selection commitment or adding a diagnostic for it (proposal "Out of Scope").
- Changing node identity, the heuristic, the nogood representation, or the unification and
  fact-store layers.

## Decisions

### D1. Every discharge is a fork, free matches included

For each remaining condition `c′` the walk visits and each add effect `e′` of the instance with
`θ″ = unify(c′, e′, θ′) ≠ FAILURE`, the planner produces a branch that discharges `c′` under `θ″`
**and** keeps the branch that leaves `c′` in place under `θ′`. Whether `θ″ = θ′` no longer decides
whether to fork; it only decides the branch's position in push order (D3) and whether two effects
collapse (unchanged: same `θ″` for the same `c′` in the same branch of the walk → one branch).

Why: the audit's F1 counterexample shows the free-match dominance argument in ADR-0008 decision 1
is wrong in the one respect that matters. The discharged child is a *relaxation* of the kept
child — same θ, same plan, same `g`, a subset of the open set, a subset of the nogoods — so every
plan the kept child reaches **as a goal-set regression** the discharged child reaches too. But the
kept condition is also a *binding site*: a later instance's add effect can unify with it and bind a
parameter that otherwise stays free, and ADR-0005 then skips the relaxed branch's solution as
unground. Relaxation does not preserve groundability. The same observation already motivated the
binding fork ("free dominates, nothing else"); this decision applies it to the not-discharged
alternative as well.

Alternatives considered:
- *Keep free-no-fork and add one extra branch per regress in which nothing beyond the selected
  condition is discharged.* Restores the pre-ADR-0008 tree (so fixes F1 as stated) with one extra
  child instead of one per free match, but leaves mixed subsets unreachable and makes the rule
  asymmetric and harder to state. Rejected for a rule the ports must implement identically from
  the text; if D1's cost proves unacceptable under D6 this is the fallback.
- *Fork only when the free match could later matter* — undecidable at the node: the binding site is
  consumed by an instance that has not been regressed yet.
- *Document F1 as a fourth completeness class.* Rejected by the user (2026-11-04): fix both.

### D2. Protected conditions join the discharge walk

After the open conditions, the walk visits the protected conditions in canonical order under the
same rule as D1. In the discharging branch the condition is removed from `protected`; it is not
moved to `open` (the instance supplies it) and it is not probed. In the kept branch it stays
protected and is probed exactly as today. The probe set becomes
`(open − selected − discharged) ∪ (protected − discharged)`.

Why this is sound: a protected `p` was resolved at an ancestor whose plan is a suffix of `P`; its
consumer is in `P`, after `o`. If `o` adds `p` under `θ″`, `p` holds immediately after `o`. Every
step between `o` and the consumer was prepended while `p` was protected and was probed against it
then, so none deletes `p`; steps prepended later run before `o` and cannot affect the state after
it. Dropping `p` from `protected` therefore loses no guarantee the plan relies on. Pending nogoods
whose `needed` fact is `p` are kept, as they are today when an open condition is discharged (Context).

Why not the narrower patch: skipping protected facts that are *identical* to an add effect fixes
the ground `Refresh` case but not the binding variant (`add p(?y)`, `delete p(a)`, protected
`p(a)`), where at probe time `p(?y)` merely unifies with `p(a)` and the delete `p(a)` is identical.
Only a fork that binds `?y ↦ a` and removes `p(a)` from the protected set covers it — which is the
discharge rule, applied to protected conditions.

Why fork rather than always discharge a free protected match: the same binding-site argument as
D1. A kept protected `p(a)` can later bind a parameter through another instance's `p(?x)`.

### D3. Push order within the walk

For each condition the walk visits, children are enumerated: the free-match discharge first (if
any effect yields `θ″ = θ′`), then the binding-introducing discharges in add-list order (collapsed
by walked-resolution equality of `θ″`), then the not-discharged branch. The walk itself visits
`open − selected` in canonical order, then `protected` in canonical order. Across the whole regress
the enumeration is the existing depth-first product over conditions, so each (subset, effect
assignment) is one branch. This writes down what all three ports already do and adds the two
things they did not have to agree on before: the not-discharged branch is now always present, and
protected conditions follow the open ones.

### D4. Which pins move, and how they are explained

Every extra child is pushed; whether it is popped before the solution depends on `f` ties.
Expected effect: `nodesExpanded` unchanged for most scenarios, higher for some, and never a
different returned plan except where a lost plan is recovered (the new cases) — a returned plan
can change only if an extra branch is popped *and* reaches a solution first, which requires it to
be cheaper, which the corpus would already have pinned. The implementation task records a
before-and-after table for every pinned scenario in every port, and explains each moved pin by
naming the extra branch that consumed a sequence number ahead of the solution's ancestor. .NET's
`benchmarks/baselines/budgets.json` is re-baselined in the same task if `SearchEffortTests` trips.

### D5. One commit for three ports and the corpus

The new `Soundness/` cases fail in any port that has not landed D1/D2, and moved pins fail in any
port that has not. There is no skip mechanism in the runners and the design offers no option to
restore the old rule. So, as `complete-clobber-check-disequality-constraints` did, the rule lands
in .NET, Rust, and TypeScript together with the corpus changes in one task. Rust leads inside the
task (the audit's measurements and the differential fuzz are there); each port's own step-reuse
and clobber unit tests are extended in the same task.

### D6. Performance ruling and the measurement that gates D1

ADR-0009's ruling applies: no regression in the common case, measured back-to-back in one
session on the existing benchmark suites. Before any contract document changes, a Rust spike
applies D1 and D2 and runs the corpus and `plant-planner` benches. If any corpus domain's
`nodesExpanded` grows by more than an order of magnitude, or the benches regress beyond noise,
D1 is replaced by its fallback (the single "nothing further discharged" branch) **before** the
documents are written, and this design is amended to say so. The audit's own ablation (keeping
the dominated branch, 30,000 seeds) recovered 8 solves and lost none; it did not measure node
counts, which is why the spike comes first.

### D7. Amend ADR-0008 and ADR-0009; no new ADR

Both fixes stay inside the architecture ADR-0001 fixes (lifted regression over goal sets, total
order, nogood clobber check). ADR-0008 gets a dated amendment stating that decision 1's free-match
rule and its "strict subset" sentence were wrong and why, pointing at D1, and marking decision 8
superseded by ADR-0009 (the marker the audit found missing). ADR-0009 gets a dated amendment
extending the add-wins exemption to protected conditions (D2). The ADR bodies above the amendment
sections stay as written, per the repository's amendment convention.

### D8. The TypeScript solution-node invariant becomes a test-time assertion

The design says the "no pending nogood at a groundable solution" check is a debug-build defect
check. .NET uses `Debug.Assert`, Rust `debug_assert!`; TypeScript has no debug build and throws
unconditionally. TypeScript gains an internal assertion helper that is a no-op unless the module is
told to assert — enabled by an environment variable the `npm run test` script sets, never by a
consumer. This keeps the check where the fuzz and corpus runs can see it and removes the one path
by which `plan()` can throw for a host. Alternatives: delete the check (loses a real bug trap);
keep the throw (contradicts the design and ADR-0002's "failures are values"). Divergence in
mechanism is language idiom under ADR-0004; the behavior — never throws for a consumer — is the
contract.

### D9. The boundary pins are measured after D1/D2 land

The fetch-and-return and consume-and-restore corpus cases pin `searchExhausted`. The former needs
`maxPlanLength: 3` to exhaust deterministically (without it the lifted `Walk` chain regresses to
the iteration cap; the description says so and names the valid plan). Their `nodesExpanded` pins
are taken after D1/D2 land, since the extra branches can move them.

### D10. One measured source for the branching cost figures

The guides say `blocks-world-sussman` 17 → 730 under `branchOverTiedConditions`, the option doc
comments say 12 → 395, and ADR-0008's context says 11 → 395. After D1/D2 move counts anyway, the
figures are re-measured once from the corpus runners and written identically into planner.md,
`concepts.md`, `performance.md`, tutorial 04, and the three option doc comments; ADR-0008's body
is left as the historical measurement it was.

## Risks / Trade-offs

- [D1 doubles children per free match; `k` free matches give `2^k` branches] → `k` is the number
  of open conditions one instance's add list matches without binding, typically 0 or 1; the extra
  children have higher `h` and are rarely popped; D6 measures before committing and names the
  fallback.
- [Moved `nodesExpanded` pins hide a behavior regression] → every moved pin is explained
  individually (D4); any changed *plan* outside the new cases is a stop-and-investigate.
- [D2 removes a protected condition and some later move depended on it being protected] → the
  soundness argument in D2 and the fuzz's zero-unsound assertion, re-run after the change in debug
  mode with the solution-node assertion active.
- [The TypeScript assertion flag leaks into the published package] → the flag is read from the
  environment inside the planner module and is not exported; `tests/surface_test.ts` continues to
  pin the public surface.
- [Re-measured branching figures differ from ADR-0008's] → expected; the ADR is historical, the
  living documents are current, and the task says which is which.

## Migration Plan

Library behavior only. Hosts see: plans where they saw `UngroundPlanStep` or `SearchExhausted`
(F1, F2 shapes), possibly higher `nodesExpanded` on some problems, no changed plans otherwise.
Patch-level release in each port under ADR-0007. Rollback is reverting the change; the corpus
pins revert with it.

## Open Questions

None that affect the specs or the task breakdown. D6's measurement decides between D1 and its
fallback inside the first task; the design is amended if the fallback is taken.

## What the spike measured

Measured 2026-11-04 on the Rust workspace (tasks 1.1 and 1.2). Nothing here is committed; the
scratch copy and patch are named at the end.

### The patch

Three edits, all in the Rust planner's regress step:

- **Discharge enumeration (D1).** After the free-match discharge and the binding-introducing
  discharges for a condition, the not-discharged branch is now always emitted. Before, it was
  emitted only when no effect matched freely. The per-condition collapse of effects yielding the
  same post-discharge substitution is unchanged.
- **Walk order (D2, D3).** The walk's condition list is `open − selected` in canonical order
  followed by `protected` in canonical order, as one indexed list. A discharged index at or past
  the open count is a discharged protected condition.
- **Regress move (D2).** Per branch, the kept open set and the kept protected set are computed
  separately. The clobber probe runs over `(kept open) ∪ (kept protected)` under the branch's
  post-discharge substitution, and the child's `protected` is the kept protected set.

### Corpus: `nodesExpanded` before and after

All 42 scenarios that carry a `nodesExpanded` pin were measured under the default ordering and
the runner's other ten orderings (canonical ascending, canonical reversed, 8 seeded shuffles; the
ten non-default ones were dumped and every ordering agreed with every other in both trees, and the
default ordering passes or fails the pin in the runner). 39 pins are unchanged. 3 moved. With the node pin check disabled, the
runner passes all 50 scenarios, so **no existing scenario's returned plan, cost, or failure kind
changed**.

| Scenario | Before | After | Why it moved |
|---|---|---|---|
| `Domains/woodcutter-reuse-ground-goal` | 5 | 6 | Regressing `ChopLog` for `felled(tree7)` freely discharges `log(tree7)`. The kept branch (`log(tree7)` still open, `f` 6) is now pushed second, ahead of the `GetAxe` child (`f` 6) that is the solution's ancestor. It is popped first and is a dead end. One extra pop. |
| `Domains/selection-loses-order-independent-plan-branching` | 8 | 10 | Under tied-condition branching, regressing `S0` for `t(?g0)` freely discharges `r`. The kept branch (`r` still open, `f` 2) takes the sequence number before the `S4` child that is the solution's ancestor (`f` 3). It is popped, and its own `f` 2 child is popped too. Two extra pops. |
| `Domains/woodcutter-three-condition-default` | 10 | 15 | The goal's `hasAxe` and `ChopLog`'s `hasAxe` precondition are two identical open conditions. Regressing `GetAxe` for one freely discharges the other. The kept branch (`f` 8) ties the solution chain's `f` 8 node with a lower sequence number, and its subtree (a plan with two `GetAxe` steps, `f` 8 to 10) all sits below the chain's `f` 12 node. Five extra pops. |

The largest growth is 1.5 times. No domain approaches an order of magnitude. The fuzz found 3
more solved domains in 3000 seeds (below), so the extra branches do recover plans.

The third row shows a cost to watch: an exact duplicate of an already-ground open condition
forks. When the condition is ground, the kept copy can still serve as a binding site for a later
instance's variables, as in F1, so D1 does not special-case it. Whether an identical duplicate
condition needs its own kept branch was not investigated.

### Benchmarks

`cargo bench -p plant-planner` (criterion), unpatched, then patched, then unpatched again, in one
session. The second unpatched run bounds run-to-run noise, which is as large as the effect.

| Bench | Unpatched | Patched | Unpatched, rerun |
|---|---|---|---|
| plan woodcutter forest, multi-condition goal | 15.00 us | 14.84 us | 14.61 us |
| plan woodcutter worked trace | 8.56 us | 7.87 us | 7.84 us |
| plan woodcutter forest (20 trees) | 12.96 us | 13.36 us | 12.44 us |
| `SchemaSet::get` hit | 29.04 ns | 27.14 ns | 27.09 ns |
| `SchemaSet::get` miss | 13.24 ns | 12.32 ns | 12.27 ns |

The two unpatched runs differ by up to 8 percent. Patched sits inside that band on every bench.
The 20-tree forest is the only one nominally slower (+3 to +7 percent), and the extra work there is
the per-regress walk list built from the open and protected conditions, not extra search.

**.NET benches (task 3.5, measured after the port landed).** BenchmarkDotNet `ShortRun`, all 25
benchmarks, pre-change tree (a copy of `dotnet/` with `Planner.cs` restored from the proposal
commit) then the post-change tree, back-to-back in one session; compared with the repository's
`benchmarks/compare-baselines.cs` (breach = mean time > 1.5× or allocations > 1.3×). Result: **no
regressions out of 25**. Largest time deltas: `GameScenarioBenchmarks.Plan` +7.8% (1.87 → 2.02 ms),
`CostFunctionBenchmarks.Plan(UseInformativeCosts: False)` +7.7%, `PlanLengthBenchmarks.Plan(3)` +7.4%;
`SchemaCountBenchmarks.Plan(20)` −8.4% in the other direction, which bounds the ShortRun noise at
about the same size as every delta. Allocations rose by at most +6.6% (the extra kept children that
are pushed and never popped). `SearchEffortTests` did not trip, so `benchmarks/baselines/budgets.json`
was not re-baselined.

### D6 verdict: D1 stands

No corpus domain grows by more than 1.5 times and the benches show no regression beyond noise.
The fallback (a single "nothing further discharged" branch) was not implemented or measured, and D1,
D3, and the `regressive-planning` delta stand as written.

### The three reproductions (task 1.2)

An untracked integration test asserts each plan under default options and under
`branchOverTiedConditions`. Patched: all six runs return the expected plan, cost 2, and the plan
validates against the initial state. Unpatched: all six fail.

| Reproduction | Expected | Patched (default / branching nodes) | Unpatched |
|---|---|---|---|
| F1: `Mk`, `Sx(?x)`, goal `[g, h(a)]` | `Sx(a), Mk` | pass (5 / 5) | `UngroundPlanStep` |
| F2 ground: `Refresh`, `Op1`, two decoys, goal `[p(a), s]` | `Refresh, Op1` | pass (9 / 9) | `SearchExhausted` |
| F2 binding: `Refresh2(?y)`, fact `r(a)`, same decoys | `Refresh2(a), Op1` | pass (11 / 14) | `SearchExhausted` |

### Differential fuzz

| Run | Default solved | Branching solved | Unsound |
|---|---|---|---|
| Unpatched, 3000 seeds, debug | 754 | 759 | 0 |
| Patched, 3000 seeds, debug (`PLANT_FUZZ_N=3000`) | 755 | 760 | 0 |
| Patched, default seed set (2000 seeds), release | 522 | 527 | 0 |

The default-seed counts are the figures task 3.4 raises the floors to (current floors 521 and 526,
so each rises by one). The debug run has the solution-node assertion active.

### Hindsight correction (task 7.2)

The audit's "F1 and F2 unfixed" note is superseded by the Hindsight document
`correction-planner-clobber-check-and-step-reuse-completeness-defects-f1-and-f2-are-fixed`, which
states both fixes, the corpus cases that pin them, the three moved pins, and the remaining
completeness-boundary classes.

### Where the spike lives

Scratch tree (a full copy of `rust/`, plus the shared `corpus/` and `fixtures/` beside it so the
runner's relative corpus path resolves), outside the repository:

- Patched: `/tmp/claude-1000/-home-scmccart-src-PlanT/47c19dae-8bac-44e4-8b7f-1ff422c8de07/scratchpad/spike/`
- Unpatched control: `.../scratchpad/spike_base/`
- Patch (planner source only): `.../scratchpad/spike-d1d2.patch`
- Reproductions: `.../scratchpad/spike_repros.rs`, copied into each tree's `tests/`
- Counts per scenario per ordering: `.../scratchpad/dump_spike.tsv` and `dump_spike_base.tsv`
- Traced planner (push and pop events by sequence number, for explaining pins):
  `.../scratchpad/spike/planner_traced.rs.txt`

Both trees also carry a corpus-runner edit that prints each ordering's count instead of stopping
at the first mismatch. That edit is a measurement aid and is not part of the rule change.
