# Design

## Context

See proposal.md for the motivation and the measurements. What shapes the approach:

- A node's expansion selects one open condition and creates children only for it: one resolve per matching fact and one regress per achieving add effect. Regression prepends, so the selected condition's achiever becomes the last step of the remaining plan. A plan whose last step achieves a different open condition has no node.
- The selection rule has four stages (fewest candidates, consumer first, destroyers first, canonical order). `branchOverTiedConditions` expands the whole stage-1 tied set and nothing beyond it.
- The audit's scratch variants and their results are in `docs/investigations/2026-12-planner-audit/` (`report.md` sections 2, 3, 7; `harness/core/planner.patch`). They are experiments driven by thread-local switches, on the Rust port only. None is a candidate implementation.
- Pinned node counts and trace fixtures depend on the exact order nodes are pushed in. Every port must expand the same nodes in the same order.
- This change is applied after `deterministic-candidate-order`, `created-node-limit`, `completeness-boundary-corrections`, and `solve-rate-yardstick`.

## Goals / Non-Goals

**Goals:**

- No solvable goal is reported as `SearchExhausted` when revisits are unbounded.
- A problem today's search solves cheaply keeps its plan and its node count.
- The first pass costs the memory today's search costs.
- One rule, stated once, with a proof. No new selection stage.

**Non-Goals:**

- Solving the movement-and-carry worlds.
- Finding cheaper plans than today where today already finds one. The first plan found is returned, as now.
- Duplicate-state or cycle detection.

## Decisions

### D1. Preferred condition and alternatives

At a node, the **preferred** condition is the one today's four-stage rule selects (the stage-1 tied set under `branchOverTiedConditions`). It gets its resolve and regress children exactly as today.

Every other open condition is an **alternative**. An alternative gets regress children only, built by the same regress move, with the same discharge enumeration, clobber probe, constraint check, and plan-length check. Alternatives are visited in canonical order, after the preferred condition's children.

An alternative gets no resolve children. Resolving moves a condition to `protected` and fixes no step order, so resolving the preferred condition first loses nothing; the proof in the selection ADR must confirm this.

Alternative considered: **every open condition gets every move at every node.** The audit ran this naive form. It hit the node limit on `blocks-world-sussman`, which today takes 17 nodes, because it reaches each plan once per order of picks.

### D2. Skip what a sibling already produces

A regress branch for alternative `c` is skipped when it discharges the preferred condition, or an alternative that comes before `c` in canonical order. That same operator instance, discharging the same set, is already a child under the earlier condition. This is what keeps the alternatives from multiplying the same plan by the number of orders it can be picked in.

The proof must show the skipped branch and the kept sibling lead to the same descendants, including their constraints.

### D3. Passes that widen

Each node carries a **revisit count**: the number of alternative moves on its path from the root. The root has 0. A child made by the preferred condition's move inherits the count; a child made by an alternative's move has it plus one.

The search runs in passes. Pass `k` has a revisit limit and never creates a child whose count would exceed it. The limits are 0, 1, 2, then unbounded, cut short at `maxSelectionRevisits` when the host sets one. Each pass starts again from the root with an empty frontier.

The passes share `maxIterations`:

| Pass | Revisit limit | Share of `maxIterations` |
|---|---|---|
| 1 | 0 | one eighth |
| 2 | 1 | one eighth |
| 3 | 2 | one quarter |
| 4 | unbounded | whatever is left |

- A pass that finds a plan returns it.
- A pass that empties its frontier without having withheld any alternative has searched everything; the call returns `SearchExhausted` (or `UngroundPlanStep`, by today's rule).
- A pass that empties its frontier having withheld alternatives ends early, and its unused share passes to the later passes.
- The last pass, which is the pass at `maxSelectionRevisits` when one is set, takes everything left. With `maxSelectionRevisits: 0` there is one pass with the whole cap, which is today's search.
- When the budget runs out in the last pass, the call returns `IterationLimitReached`.

Timeout, cancellation, and the created-node limit span the whole call and are not divided. `maxPlanLength` applies in every pass.

Why passes: the first pass is today's search, node for node, so the plan and `nodesExpanded` of anything it solves do not move, and it creates no alternative nodes, so it costs today's memory. Why shares: today's search does not always end. On fetch-and-return with default options it extends a chain of lifted moves until the cap. If the first pass kept the whole cap, the most common failing idiom would still fail.

Alternatives considered:

- **One queue, with a cost penalty per revisit.** The audit's best solve rate (491 of 623 on the hand-written worlds, with duplicate detection on). It interleaves alternatives with today's nodes, so node counts move for problems that are solved today (19 times the nodes on the lumberjack world), every alternative is held in memory from the start, and the penalty is a tuning constant with no argument behind it.
- **First pass keeps the whole cap; later passes run only if it exhausts.** No pinned result can move at all. But nothing improves where today's search runs to the cap.
- **One search with a deferred frontier, no restart.** No work is repeated. It must hold every alternative node while the first band runs, and the audit measured about 1.2 GB per call for variants that hold them, against about 100 MB today.
- **Equal shares, a larger first share, or more passes.** Not measured. The shares above are the ones the audit ran, at a cap of 20,000. A first share of one half would protect hosts that plan under a small cap (see Risks) at the price of reaching the alternatives later. D11 decides between them with numbers.

Shares are whole-number divisions of `maxIterations`, rounded down, and the last pass takes the remainder, so the shares always sum to the cap. Under a cap below 8 the first passes get no iterations and the last pass does all the work.

### D4. What a call reports

`nodesExpanded` is the total over all passes. `closestGoalSet` is the best over all passes, by today's rule. A plan is the first one found; passes do not look for a cheaper plan.

### D5. The completeness claim, and what proving it means

The claim the selection ADR must state and prove:

> If the goal has a plan (a sequence of ground operator instances that is valid from the initial state, reaches the goal, and is no longer than `maxPlanLength` when that is set), then with `maxSelectionRevisits` unbounded the search space contains a node for a plan that reaches the goal. So the search returns a plan, a tripped bound, or `UngroundPlanStep`, and never `SearchExhausted`.

The audit's outline: take any node and any plan that finishes it. If the plan is empty, every open condition holds in the initial state, and resolving the preferred condition makes progress. Otherwise look at the plan's last step. If it supplies no open condition, drop it. If it supplies some, the regress through it for the first such condition in the visiting order is among the children. Induction on plan length.

That outline is at the ground level and has not been checked. The proof must cover the lifted search as specified: standardize-apart, discharge forks and the not-discharged branch, protected conditions and their discharge, constraints recorded by the clobber check, the skip rule in D2, and the unground-solution skip. It is a task for formal review, and it is the first gate of this change. If the claim is false as stated, the change stops and the ADR records the counterexample.

Soundness: alternatives use the regress move unchanged, so every node still passes the checks the soundness argument rests on. The proof task confirms that argument nowhere relies on which condition was selected.

### D6. The selection stages only order the search

After this change, no stage decides whether a plan can be reached. The selection ADR records that a missed plan is not a reason to add or change a stage, and that a change to the preference is accepted on the solve-rate yardstick, not on a named example.

### D7. `maxSelectionRevisits`

A per-call option: a whole number 0 or more, or unbounded, which is the default. It bounds the revisit count of any node. A negative value is rejected by the options' validated construction, like the other bounds. With a value set, `SearchExhausted` means only that the bounded search found no plan.

It exists because a wider search makes an unsolvable goal slower to report. A host that polls many goals and wants a fast "no" sets `0` and gets today's behaviour.

### D8. `branchOverTiedConditions` is unchanged

It still makes the whole stage-1 tied set preferred. It no longer decides reach, so it is now only a way to change the order of the search. Removing it is a breaking API change with no urgency, left to a later change.

### D9. Observation

One new event, **pass started**, carries the pass's revisit limit and iteration share. It is delivered before the pass's root is created, for every pass after the first. Node ids keep counting up across passes, so each pass's root has a fresh id. Events inside a pass are today's events, with one addition: the selection event for an alternative is marked as an alternative. A node created by an alternative's regress is an ordinary regress event whose `condition` names the alternative.

The first pass's events are exactly today's events. A trace fixture whose search ends in the first pass is not edited; one whose search goes past it is recorded again, or pinned to the first pass with `maxSelectionRevisits: 0`.

### D10. Corpus and fixtures

- The format's `options` gains `maxSelectionRevisits`.
- Scenarios that pin a selection miss under default options flip to their plans: `fetch-and-return-selection-commitment`, `consume-and-restore-selection-commitment`, `selection-commitment-boundary`, `reuse-beyond-selection-default`. Each keeps a twin with `maxSelectionRevisits: 0` and today's expectation, so the first pass stays pinned.
- Scenarios that expect a plan are not edited. If one moves, the first-pass guarantee is broken and the change is wrong.
- Scenarios that expect `searchExhausted` on a goal with no plan keep the outcome, and their `nodesExpanded` pins are re-recorded, since exhausting now takes every pass.

### D11. The gate before the ports

Before any port is changed, the design is built once in a scratch copy of the Rust port and run on the solve-rate yardstick and the corpus, under a hard memory cap, at iteration caps of 200, 2,000, and the default. The numbers recorded in this document from that run:

- per world: solvable goals solved, and unsolvable goals that exhaust against those that trip a bound;
- any goal solved today and not solved by the design;
- any solvable goal reported `SearchExhausted`;
- peak memory of the costliest call.

The change proceeds only if no solvable goal is reported exhausted, no world's solved set loses a goal, and no corpus scenario that expects a plan moves. If a goal is lost because today's search needs more than the first share, the shares are revised here and measured again before going on.

## Risks / Trade-offs

- [The proof fails or needs a different rule] → It is the first task. Nothing else starts before it passes review.
- [A problem solved today needs more than one eighth of the cap, and is lost or found later with a different plan] → D11 counts these before any port changes. None was seen on the corpus at the default cap, where the largest solved scenario takes 164 nodes.
- [A host that plans under a small cap, say 500 iterations to bound latency, gets a first pass of 62] → This is the same risk at a size where it is likely. D11 runs the corpus and the yardstick at caps of 200 and 2,000 as well as the default, and the shares are changed if goals are lost there. Until a host has checked, `maxSelectionRevisits: 0` gives it today's search under its cap.
- [Unsolvable goals take longer to report, and some trip the cap instead of exhausting] → Stated as a breaking behaviour in the proposal; `maxSelectionRevisits: 0` restores today's cost; the yardstick reports the split.
- [Later passes repeat the work of earlier ones] → Accepted for the first pass's guarantees. The repeat is bounded by the shares: at most one half of the cap is spent before the last pass.
- [Memory in the last pass] → The created-node limit bounds it. D11 records the peak.
- [The created-node limit counts nodes over the whole call, and each pass creates its nodes again, so a call can return `NodeLimitReached` before its iteration cap] → Counting over the call keeps the limit exact and simple, as `created-node-limit` specifies it. D11 records how often this happens at the default limits; if it is common, the remedy is a larger default, decided there.
- [The measured gains do not carry over to this schedule without duplicate detection] → D11 measures this design itself. The completeness claim does not depend on the schedule.
- [Three ports drift on pass boundaries] → The shares are whole-number divisions of `maxIterations`, stated once in the design; trace fixtures that cross a pass boundary pin them.

## Migration Plan

The ports land together, because the corpus and fixtures are shared. Hosts need no code change. The release note names the behaviour change for unsolvable goals and the option that restores today's cost. Rollback is the option: `maxSelectionRevisits: 0` is today's search.

## Open Questions

- Whether `branchOverTiedConditions` should be removed in the next breaking release.
- Whether a later change should add duplicate-state detection, which the audit found makes some never-ending first passes end. It needs a memory design first.
