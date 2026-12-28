# 8. Step reuse in regression, with reuse-aware condition selection

Date: 2026-09-17

## Status

Accepted

## Context

PlanT's planner is a lifted regressive A\* search over goal sets ([ADR-0001](0001-lifted-backward-search-over-prolog-style-fact-store.md)).
A regress move unifies one selected open condition with an operator's add effect, replaces that
condition with the operator's preconditions, and prepends the instance to the plan. Two properties
of that move, both from the shared design and therefore present in every port, make the planner
fail on problems it should solve.

**A regress discharges only the selected condition.** If the chosen instance's add list also
achieves another open condition, that other condition survives and must be achieved again, by a
second instance. In the woodcutter domain — `GetAxe` (cost 2), `ChopLog(?tree)` (cost 4; adds
`log(?tree)` and `felled(?tree)`, deletes `mature(?tree)`), `MakeFirewood(?log)` (cost 1), with 20
mature trees — the goal `[hasFirewood, felled(tree7)]` returns `SearchExhausted` after three node
expansions, measured against the Rust implementation. The three-step plan
`GetAxe, ChopLog(tree7), MakeFirewood(tree7)` is valid and unreachable: `ChopLog(tree7)` achieves
both `log(?log)` and `felled(tree7)`, but only one of them is discharged, so a second `ChopLog` is
forced and the clobber check — correctly — prunes it, because its delete `mature(?tree)` unifies
with the protected `mature(tree7)`.

**Which condition is selected decides whether reuse can fire at all.** The first-regressed
condition's achiever becomes the *last* step of the plan. Selection is fewest-candidates-first with
ties broken toward the first condition in the open list, so the order a host writes its goal in
decides the answer: `[hasFirewood, felled(tree7)]` and `[felled(tree7), hasFirewood]` are the same
goal, and only one of them can reach the three-step plan. A guarantee that depends on goal-list
order is not a guarantee.

The existing design acknowledged the first property only indirectly — a heuristic footnote about
`h` being "not strictly admissible when one operator achieves several conditions at once", and a
.NET test comment about the planner not "recognizing reuse". The corpus pinned neither case.

Changing how a regress transforms a search node is an algorithm change, which under
[ADR-0004](0004-multi-language-implementations-in-one-repository.md) must be decided once for every
implementation rather than per port. The design work is
[Epic 14's design](../../openspec/changes/archive/2026-09-21-regression-completeness-step-reuse/design.md); every claim below
was measured by running the rules against the Rust implementation rather than argued in prose, per
the repository's think-in-code rule.

The alternatives weighed, each rejected on evidence:

1. **Greedy discharge** — discharge every open condition the instance's add list unifies with, in
   one child. Simplest and cheapest, and it *introduces a new completeness loss*: with `Make(?y)`
   adding `p(?y)` and `q(?y)`, precondition `ready(?y)`, a state holding `ready(b)` and `q(a)`, the
   goal `[p(?x), q(a)]` goes from returning `Make(b)` to `SearchExhausted`, because discharging
   `q(a)` forces `?y ↦ a`.
2. **Forced-only discharge** — discharge only where unification adds no bindings. Safe and free,
   but it does not recover the motivating case: the discharge that matters binds `?t ↦ tree7`, so
   `[hasFirewood, felled(tree7)]` still exhausts at three nodes.
3. **A canonical tie-break with no reuse awareness** — makes selection a function of the open set,
   so goal order stops mattering, but recovers nothing: `felled(tree7)` sorts before `hasFirewood`
   and both orders then exhaust at five nodes. Order-independent failure is still failure.
4. **Branching over every tied condition, by default** — recovers strictly more than any
   single-choice rule, and costs 164 → 6,653 nodes expanded on the corpus's `survival-agent`
   domain, 11 → 395 on `blocks-world-sussman`, and 0.01 s → 0.15 s on the release-mode corpus
   suite. That fails the performance ruling this epic is held to.
5. **Branching over every open condition, tied or not** — a one-condition goal went from 6 to 66
   nodes, a variable goal from 3 to 295, and two existing corpus scenarios failed outright.

## Decision

**1. A regress discharges every open condition the chosen operator instance achieves.** When
regressing selected condition `c` through add effect `e` of a standardized-apart instance, with
`θ′ = unify(c, e, θ)`, the planner walks the remaining open conditions in the canonical order below
and, for a condition `c′` and an add effect `e′` of that same instance with
`θ″ = unify(c′, e′, θ′) ≠ FAILURE`:

- if `θ″ = θ′` under [ADR-0006](0006-substitution-equality-is-walked-resolution.md) walked-resolution
  equality — the discharge introduces no bindings — `c′` is discharged with **no branch**. This is
  free and strictly dominating: the substitution is unchanged and the child's open set is a subset
  of the alternative's, so every plan reachable without the discharge is reachable with it at no
  greater cost. The dominance is over the not-discharged alternative alone. It does **not** extend
  to a binding-introducing discharge of the same `c′` through a different add effect, and a planner
  that stopped at the first free match would lose plans: because the clobber check probes the
  substitution as it stands (decision 2) rather than as it could later become, the free branch is
  the least-bound and so the most exposed to conservative pruning. [Rationale superseded by ADR-0009, which removed conservative pruning; see the 2026-11-04 amendment below on this decision's no-fork rule.] A schema whose add list holds
  both `p(a)` and `p(?y)`, deleting `d(?y)`, demonstrates it — discharging `p(a)` for free leaves
  `?y` unbound, so the probe `unify(d(?y), d(c))` prunes the branch, while the bound alternative
  `?y ↦ a` makes the same probe fail and survives. Adding an add effect would then *reduce* the set
  of reachable plans, contradicting the monotonicity below. A free match therefore suppresses only
  the not-discharged fork for `c′`; every other add effect that unifies with `c′` still forks;
- otherwise the discharge binds something and may be the wrong choice, so the planner **forks**:
  one continuation discharges `c′` under `θ″`, one leaves it open under `θ′`. A condition that
  unifies with several add effects under different bindings forks once per effect.

Today's search tree is therefore a subset of the new one: the discharge rule can only add reachable
plans, never remove one.

**2. The clobber check is probed against `(open − selected − discharged) ∪ protected`, under the
substitution that results from every discharge.** A delete effect is not probed against a condition
the same instance adds, because within one action the add wins (`result = (state − deletes) ∪ adds`);
and a more-bound substitution produces fewer false unifications, so the check prunes strictly less
without becoming any less sound.

**3. Condition selection is a function of the open conditions, the initial state, and the schemas —
never of their order.** Among the conditions tied for the fewest candidates, the planner prefers one
whose achievers' *preconditions* are supplied by another tied condition's achievers' *add lists* —
regress the consumer first, so the supplier is regressed later and can discharge both. The relation
is computed at the `(functor, arity)` level, never by unification, from two tables built once per
`Plan` call: `needs[k]`, the precondition keys of every schema whose add list contains `k`, and
`supplies[k]`, those schemas' add keys. Conditions still tied on that score are then separated by a
**destroyers-first** rule, supported by a third table `destroys[k]` (the delete keys of the same
schemas): prefer a condition whose achievers' deletes intersect another tied condition's achievers'
preconditions. Because the first-regressed condition's achiever becomes the last plan step,
regressing the destroyer first places it last, where its deletes can no longer clobber what the
plan still needs. Omitting this rule costs plans: a deterministic tie-break that picks the destroyed
side does so for every goal order, losing cases positional tie-breaking found for some — state
`{s, m}`, `MakeZed` (pre `s`, adds `zed`, deletes `m`), `MakeAlpha` (pre `m`, adds `alpha`), goal
`[zed, alpha]`, whose cost-2 plan `MakeAlpha, MakeZed` is unreachable if `alpha` is selected first.
Remaining ties fall through to the canonical order. The rule is a discriminator, not a guarantee:
where both stages score equally — as on the woodcutter goal `[hasFirewood, felled(tree7), hasAxe]`,
whose two surviving conditions tie at consumer score 1 and destroy score 0 — the canonical order
decides and may decide wrongly. That case's blocker is conservative clobber pruning rather than
selection, and Epic 16 owns it.

**4. The canonical condition order is structural, not textual**: functor by Unicode scalar value;
then arity; then arguments left to right, constants before variables, constants by kind tag in the
term model's variant order (string, long, double, boolean) then by value — strings by scalar value,
longs numerically, doubles by numeric value with `-0.0` equal to `0.0` — and variables by name then
standardize-apart generation. A rendering-based comparison is specifically rejected: .NET's ordinal
string comparison is UTF-16 code-unit order and Rust's is code-point order, and they disagree above
the BMP, which is the class of divergence [ADR-0006](0006-substitution-equality-is-walked-resolution.md)
and Epic 13 exist to prevent.

**5. Tied-condition branching is available per call, and off by default.** `PlannerOptions` gains
`BranchOverTiedConditions` (C#), `branch_over_tied_conditions` (Rust), `branchOverTiedConditions`
(corpus `options`), a boolean defaulting to `false`. Set, it expands every tied-best condition
instead of one, recovering plans the default rule's heuristic cannot see, at a cost the host
chooses.

**6. `PlanningDiagnostics.closestGoalSet` is reported in the canonical order**, so permuting a
goal's conditions changes neither the plan, nor its cost, nor the diagnostics.

**7. Soundness is not weakened.** Every returned plan still simulates to the goal from the initial
state, and the corpus runner checks exactly that for every `plan` expectation it evaluates.

**8. Conservative-prune losses are knowingly left in place.** [Superseded by [ADR-0009](0009-complete-clobber-check-through-nogoods.md), which discharged this decision.] A delete effect that is merely
*unifiable* with a needed condition still prunes the branch, so a solvable goal can still return
`SearchExhausted` — the woodcutter goal `[hasFirewood, mature(tree7)]` does, although chopping any
other tree achieves it. [Epic 16](../../openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/proposal.md)
owns that loss and the disequality constraints that would lift it; [`docs/designs/planner.md`](../designs/planner.md)'s
Deferred list keeps the entry, now pointing at that epic.

**9. The performance ruling this decision is held to**: no regression in the common case, where the
common case is every workload the benchmark suites measure today **plus nodes expanded on every
corpus scenario**. The node-count gate is not a nicety — every existing benchmark goal is a single
condition, so the benchmarks alone did not see the cost of alternative 4. Measured under this
decision's rules: `survival-agent` 164 → 164, `blocks-world-sussman` 11 → 12,
`blocks-world-stack` 9 → 9, and the full 442-test Rust suite passes unchanged.

**Amendment, 2026-09-18 (measured at implementation).** Decision 9's ruling was written before the
rules were built; this records what they actually cost. Corpus node counts held everywhere: no
scenario exceeds its figure, and .NET and Rust agree exactly on all 34 planner-calling scenarios.
The .NET benchmark suite shows no regression (`GameScenarioBenchmarks` 2.38 → 2.15 ms, node counts
unchanged). Rust's `plan_domain` suite moved in both directions: the 20-tree forest workload is consistently
**faster** (measured at ~20–25% across sessions), while the three-schema worked trace is **slower**
by a fixed per-call cost. Two independent back-to-back measurement sessions on the same machine put
that at +26% (21.2 → 26.8 µs) and +55% (26.5 → 41 µs) respectively; the same HEAD code measured
26.8 µs in one session and 41 µs in the other, so this box's session-to-session variance is itself
~1.5×, and the honest statement is that the residual is *somewhere in that range* on the smallest
workload either suite contains. Benchmark figures here are comparable only within one back-to-back
session, never across them.

The first implementation was far worse — roughly 3× on that workload — because the
`needs`/`supplies`/`destroys` relations were built eagerly on every call while their only reader is
never invoked on a domain with no ties; they are now built lazily, once, on first use. That
diagnosis is confirmed: instrumentation shows zero relation-table builds on this workload, so the
lazy tables are *not* the residual's cause. Both implementations build them lazily — the fix landed
first in Rust, where the smallest benchmark exposed the cost, and was carried to .NET during the
epic's simplify pass once the asymmetry was noticed. .NET's own suite could not have caught it: its
smallest workload is milliseconds, where a fixed cost of this size is under half a percent.

What the residual *is* has not been profiled, and this record does not claim otherwise. Candidates,
for whoever takes it up: allocation inherent to discharging every condition an instance achieves
(which this design requires and which could only be removed by changing what the planner computes),
and the `String`-keyed bucket tables plus per-node key construction (which this design does *not*
require and could in principle be made cheaper). The cost is accepted as measured on a three-schema
micro-domain no host resembles; it is not accepted as understood. Worth recording for whoever tunes
this next: the forest speed-up was real from the start and was entirely masked by the eager table
cost.

**Amendment, 2026-09-18 (what is actually enforced).** A whole-epic audit found decisions 9 and 10
claim more enforcement than exists, and this records the truth rather than leaving the stronger
reading standing. Decision 9's "nodes expanded on every corpus scenario" was a discipline this epic
applied by hand at every commit — it is not an automated regression test. `corpus/FORMAT.md` has no
nodes-expanded expectation field; the Rust runner only prints counts behind
`PLANT_REPORT_NODES_EXPANDED`, and .NET's only automated performance check is the BenchmarkDotNet
baseline comparison, which covers the benchmark workloads rather than the corpus. A future change
that inflated node counts on a corpus scenario would not fail any gate. Decision 10's cross-language
binding is correspondingly narrower than its sentence implies: the shared corpus genuinely binds the
two implementations on exact-plan identity (most new scenarios assert exact steps) and on soundness
(every `plan` expectation is simulated by both runners), but it cannot bind them where it
deliberately under-specifies — property-matched expectations permit different equally-cheap plans —
and three requirements the design assigns to mirrored unit tests rather than corpus data
(`Make(?y)`, `Refresh(?x)`, and the diagnostics-permutation case) are cross-checked only by each
language's own hand-written test. Making the node-count gate real would mean adding a
nodes-expanded expectation to the corpus grammar, which is a `FORMAT.md` change and a decision of
its own; it would also give `discharge-duplicate-effects` a way to pin what it currently only
exercises. Recorded here as future scope, not done.

**10. This decision binds every implementation.** .NET and Rust implement it identically, judged by
the shared scenario corpus; the TypeScript port inherits it as part of the contract it must satisfy,
including the `branchOverTiedConditions` option in the corpus format.

**Amendment, 2026-09-23 (decision 3's closing sentence, half right).** Decision 3 says of the
woodcutter goal `[hasFirewood, felled(tree7), hasAxe]` — whose two surviving conditions tie at
consumer score 1 and destroy score 0 — that "that case's blocker is conservative clobber pruning
rather than selection, and Epic 16 owns it." [Epic 16's design](../../openspec/changes/archive/2026-09-24-complete-clobber-check-disequality-constraints/design.md)
measured this and found it half right. With the complete clobber check
([ADR-0009](0009-complete-clobber-check-through-nogoods.md)) and default options, the goal now
succeeds in all six goal orders (10 nodes each), returning the five-step, cost-13 plan
`GetAxe, ChopLog(t), MakeFirewood(t), GetAxe, ChopLog(tree7)` for some tree `t ≠ tree7`. So
conservative clobber pruning was indeed *a* blocker, and lifting it does recover *a* plan for every
order, exactly as decision 3 predicted. But the cost-7 optimum
(`GetAxe, ChopLog(tree7), MakeFirewood(tree7)`) is not reached by the complete check alone: it still
requires `branchOverTiedConditions` (25 nodes). Once the clobber check stops over-pruning, the
canonical tie-break between the two equally-scored conditions is what stands between the default
rule and the cheaper plan — the tie-break among tied conditions, i.e. tied-selection reach, which
`branchOverTiedConditions` recovers. Conservative pruning blocked *a* plan; tied-selection reach
blocks the *optimum*. Recorded here, in the same change as ADR-0009, so no accepted ADR is left asserting
something Epic 16 disproved. Decision 8's disposition (the loss itself, and the disequality
constraints that lift it) is unchanged by this amendment; see ADR-0009 for that.

## Amendment (2026-11-04): free-match discharge is not dominating

A planner audit on 2026-11-04 (a formal argument plus a differential fuzz of about 54,000 random
domains against brute-force forward search) found that decision 1's no-fork rule for free matches,
and the sentence "Today's search tree is therefore a subset of the new one", are wrong under
[ADR-0005](0005-bindable-parameters-and-ungrounded-plan-steps.md)'s groundness rule. Decision 1
called a free discharge "strictly dominating". That argument is sound for goal-set regression and
unsound for groundability: the discharged child is a *relaxation* of the kept child (same
substitution, same plan, same `g`, a subset of the open set, a subset of the nogoods), but the
condition the kept child leaves open is also a *binding site*. A later instance's add effect can
unify with it and bind a parameter that otherwise stays free, and ADR-0005 then skips the relaxed
branch's solution as unground. Relaxation does not preserve groundability.

**The counterexample.** Schemas `Mk` (precondition `k`; adds `g`, `h(a)`) and `Sx(?x)` (adds
`h(?x)`, `k`), empty state, goal `[g, h(a)]`. Regressing `g` through `Mk` matches `h(a)` freely, so
under decision 1 it is discharged with no fork. The open set is `{k}`; regressing `k` through
`Sx(?x)` never binds `?x`; the search returns `UngroundPlanStep` after 3 nodes in every port. The
plan `Sx(a), Mk` is valid at cost 2, and the planner as it stood before this ADR found it: the kept
branch leaves `h(a)` open, so `Sx`'s binding fork on `h(?x)` grounds `?x` to `a`. The fuzz put the
loss at about 0.1% of solvable random domains, found no unsound plan either way, and found that
keeping the kept branch recovers the plans and loses none.
[`corpus/Soundness/free-discharge-keeps-grounding-branch.json`](../../corpus/Soundness/free-discharge-keeps-grounding-branch.json)
pins it, with the ablation that drops the kept branch.

**The replacement rule.** Every discharge is a fork, free or binding: for each remaining condition
and each add effect of the instance that unifies with it, the planner produces the discharging
branch and keeps a branch that leaves the condition in place. A free match keeps its place first in
push order, and the collapse of effects that yield the same substitution for one condition is
unchanged. The not-discharged branch is enumerated last for its condition. Decision 1's "free
matches suppress only the not-discharged fork" is withdrawn; its binding-fork half stands. The
pre-step-reuse tree is again a subset of the planner's, because the branch in which nothing beyond
the selected condition is discharged is always present. The rule is stated once, in the design
section "Step Reuse" of [`docs/designs/planner.md`](../designs/planner.md), with the push order
written down in "Push order".

**Cost.** Extra children consume push-order sequence numbers, so some pinned `nodesExpanded`
values rose. On the corpus three pins moved (5 to 6, 8 to 10, and 10 to 15), none by more than
1.5 times, and no returned plan, cost, or failure kind changed; the change's design record has the
table and the benchmark comparison, which showed no regression beyond noise.

**This amendment does not alter the rest of decision 1.** The binding-introducing fork, the
duplicate-effect collapse, and the dominance of a discharge over the not-discharged alternative *as
a goal-set regression* all stand. Decision 8 and the line-82 rationale carry a one-line marker
pointing at ADR-0009, which this record's body had not been marked as superseded by. ADR-0009's own
2026-11-04 amendment extends the add-wins exemption of decision 2 to protected conditions, which
the same walk now covers.

## Amendment (2026-12-25): selection depends on names, and its two recorded limits are one

The December 2026 audit ([report](../investigations/2026-12-planner-audit/report.md),
[`soundness.md`, section 7](../investigations/2026-12-planner-audit/soundness.md)) measured two
things this record does not say. No decision changes.

1. **Results depend on names.** The canonical order of decision 4 compares functor names, constant
   values and variable names, so a consistent renaming can change which tied condition is selected,
   and with it whether a plan is found. In 4,000 generated worlds on the Rust port, success or
   failure changed in 29 when every predicate was renamed and in 9 when every constant was. Those
   counts include cases where one side hit the iteration limit. The smallest logged example involves
   no limit: with the fact `p0(d,d)` and the goal `p1(d,d), p1(d,e)`, the planner returns
   `S1(d,e), S1(d,d)` at cost 4 after 7 nodes; with `d` renamed to `w` and `e` to `v` everywhere, it
   returns `SearchExhausted` after 2 nodes.
2. **Two recorded limits are one cause.** The "reachable limit" under Consequences, and the
   "selection commitment" that [ADR-0009](0009-complete-clobber-check-through-nogoods.md) records,
   are two forms of the same cause: selecting a condition fixes its achiever as the last step of the
   remaining plan, and the search never revisits that choice. In the first the conditions tie, and
   `branchOverTiedConditions` helps. In the second they do not, and it does not.

## Amendment (2026-12-27): the search revisits selection

[ADR-0020](0020-condition-selection-is-a-preference-the-search-can-revisit.md) amends decisions 3
and 5. The selection rule is unchanged, but it now picks the *preferred* condition of a node: a later
pass of the search also regresses the others. The stages therefore order the search and no longer
decide whether a plan can be reached. `branchOverTiedConditions` keeps its meaning. It is no longer
the only way to recover a plan the rule cannot see, and it stays as a way to change the order.

## Consequences

**Positive:**

- Plans that reuse a step are reachable: `[hasFirewood, felled(tree7)]` returns
  `GetAxe, ChopLog(tree7), MakeFirewood(tree7)` at cost 7 in 7 node expansions, where it returned
  `SearchExhausted` before.
- Some existing goals get *cheaper* plans, because a shared precondition is now achieved once:
  `[felled(tree1), felled(tree2)]` goes from a four-step cost-12 plan with two `GetAxe` steps to a
  three-step cost-10 plan with one.
- A reused step is one entry in the plan, so it is charged once in `g` and once in the reported
  total cost with no special casing.
- The answer no longer depends on the order a host writes its goal conditions in — plan, cost, and
  diagnostics alike.
- The completeness boundary is now stated and pinned rather than inferred: the corpus carries both
  the recovered plans and the losses that remain, each scenario saying which rule it pins.

**Negative / risks:**

- **Behavior change for existing consumers.** Goals that returned a plan may return a different,
  cheaper one. Under [ADR-0007](0007-shared-minor-versions-with-per-language-patch-releases.md) this
  is a minor bump in both languages, and a `0.x` host pinning an exact plan will see it. The rule
  for the corpus: a scenario's plan may change only to a cheaper valid plan, or to a different
  equally-cheap valid plan, and the change is recorded in that scenario's description with its
  reason.
- **The selection rule is a heuristic, not a proof.** It swaps one heuristic for another: it
  recovers what positional tie-breaking missed, and could in principle miss a case positional
  tie-breaking happened to hit. The whole existing suite passing is evidence that nothing pinned is
  lost — it is not a completeness argument, and this record does not present it as one.
- **The default rule has a reachable limit.** When the consumer/supplier relation is more than one
  regression deep, the rule cannot see it: a woodcutter variant where `MakeFirewood` needs a plank
  and `MakePlank` needs a log returns `SearchExhausted` by default and a cost-8 plan with
  `branchOverTiedConditions` set, at 62 nodes. Both outcomes are pinned in the corpus so the limit
  is a documented contract rather than a surprise.
- **One more public option to carry**, in three surfaces (C#, Rust, corpus format), plus both
  corpus runners, which reject unknown `options` properties and must learn this one.
- **Branching factor.** A binding-introducing discharge doubles a branch, and the option, when set,
  multiplies expansions by the number of tied conditions — 40× on `survival-agent`. The default
  path is measured at parity; the option's cost is the host's to accept, and the guide states it.
- **Heuristic admissibility is no better, and its caveat changes reason.** `h` counts open
  conditions unsatisfiable in the initial state; with step reuse one instance may discharge several
  of them, so `h` still overestimates and plans remain near-optimal rather than provably optimal.
  The design now states that reason instead of implying it.
