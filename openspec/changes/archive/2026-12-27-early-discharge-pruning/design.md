# Design

## Context

See proposal.md for motivation. "Step Reuse", "The Clobber Check" and "Push order" in `docs/designs/planner.md` define the walk this change touches. Facts that shape it:

- The walk visits the remaining open conditions and then the protected ones, each in canonical order. At each it forks: a free discharge, the binding discharges, then not discharged. Since `created-node-limit` it holds one path at a time, but still completes every branch before the clobber probe and the constraint check.
- Both checks are permanent. A branch's substitution only grows, and two facts that are identical stay identical, two that do not unify never will ("Monotonicity" in the design, rule 3).
- The order of nodes and of events is a contract, pinned by the corpus and by `fixtures/search-trace/`.
- The walk was prototyped in a copy of the TypeScript port on 2026-12-27, with the rules below. The figures in this document come from that copy, on one machine, some with other runs in parallel. Rust and .NET have not been measured.

## Goals / Non-Goals

**Goals:**

- Work on a regress that cannot succeed does not grow with the number of its branches when one settled fact rules them all out.
- The nodes created, their order and numbers, and every outcome not decided by the clock stay the same.
- All three ports give the same events.

**Non-Goals:**

- A guarantee on the time of a call. See Risks.
- Fewer nodes. This change only makes rejected work cheaper.

## Decisions

### 1. Three reasons to abandon a partial branch

A partial branch has a substitution θ, and has settled some conditions as discharged or kept. The rest are still to visit. It is abandoned when, under θ:

- **(a)** a delete effect is identical to a kept condition;
- **(b)** a delete effect is identical to a condition still to visit, and no add effect of the instance unifies with that condition;
- **(c)** a pending constraint of the parent node is violated.

Each is permanent, so every completion would be rejected today, by the clobber probe for (a) and (b) and by the constraint check for (c). No node is lost.

(b) matters most. The walk visits protected conditions last, so without (b) a delete of a protected fact is met only after every choice about the open conditions. A prototype with (a) and (c) alone finished 676 branches where the current walk finishes 2,098,738, and took just as long (12.7 s against 11.5 s). With (b) the same goal took 0.1 s.

*Alternative: visit the conditions that a delete can hit first.* It needs no look-ahead, but it changes push order, and with it sequence numbers and every pinned count.

*Alternative: a bound on candidates examined* (alternative 4 of ADR-0019). It ends such a call sooner, but the goal still fails, for a reason that has nothing to do with the goal. It can be added on top.

### 2. When the checks run

- When the walk starts, under θ′, and when it reaches a **binding** discharge: (a), (b) and (c).
- When it reaches a **not-discharged** alternative of a condition that some add effect could supply: (a), for that condition only. θ has not changed, so nothing else can be newly settled.
- When it reaches a **free** discharge, or keeps a condition that no add effect can supply: nothing. The first adds no binding and keeps nothing more, and the second was covered by (b).

An alternative is checked when the walk **reaches** it, not when the walk lists it, so that rejections and nodes come out in walk order.

A completed branch can then no longer be pruned by the clobber probe or by a parent's constraint. The probe still runs, because it records the new constraints, and the constraint check still runs, because it drops settled and duplicate ones. A prune or a violation there is a planner defect: a debug assertion where the port has them, never a planning failure.

### 3. One candidate, one rejection

An abandoned partial branch is **one candidate**. It takes one candidate checkpoint and gives one `CandidateRejected`, in the place of the branches it would have led to. The checkpoint rule of ADR-0019 needs no change: the walk goes from one candidate to the next in at most one step for each remaining condition.

The reason is chosen as today, so a regress with nothing to discharge gives exactly the event it gives now:

1. `DeletesNeeded` first. Take the delete effects in delete-list order and, for each, the node's open conditions and then its protected ones, in the node's own order. The first pair that satisfies (a) or (b) gives the fact.
2. Then `ViolatesConstraint`, from the first violated constraint in the parent's order.

The reason's `fact` is rendered under the partial branch's θ. Both facts of the pair are identical there, so it may hold a variable that a completed branch would have bound. That is already true of rejections today.

*Alternative: report every completion as today.* That is the exponential work this change removes.

*Alternative: a new event kind or a count of the branches covered.* The count is a product that would need its own walk, and no host has asked for it.

### 4. Tie scores by functor and arity

The consumer-first and destroyers-first scores depend on a condition's functor and arity, and on those of the other tied conditions. Two tied conditions with the same functor and arity have the same score, because each still sees the other. So a score is computed once for each distinct functor and arity in the tie. On `keys.plain` at 1,000 iterations this halved the time (51.9 s to 27.9 s). It is in this change because the same goals show it: they carry up to 1,000 open conditions.

### 5. Amendment notes, not a new ADR

The search, its order and its outcomes do not change, so ADR-0001, ADR-0008 and ADR-0009 stand as written. Two ADRs get a dated note:

- ADR-0014: a rejection may stand for several ways of applying an operator.
- ADR-0019: its consequence "time is still unbounded under default options when candidates are rejected instead of created" is narrowed. The largest known cause is removed, and time is still not bounded.

### 6. What pins it

`doomed-regress-stops-early` has one fact, one operator and thirty-one goal conditions. The planner resolves `site`, then regresses `part(p01)` through `Build`, which deletes the now protected `site`. Today that regress has 2^29 branches. The current TypeScript walk had rejected 4.6 million of them, with an observer attached, when it was stopped after 8 s. The prototype returns in 2 ms with one rejection. A trace fixture over the same scenario pins that rejection.

The corpus pins (a) already, through `protected-condition-readded-by-same-step`. Unit tests in each port cover (a), (b), (c), the order of reasons, and the place of a rejection between two created nodes.

## Evidence from the prototype

TypeScript port, 2026-12-27.

| Check | Result |
|---|---|
| The port's own tests, corpus and trace fixtures included | all 862 pass, no expectation edited |
| 1,531 goals of the solve-rate fixture at 200 iterations, current walk against prototype | 1,528 give the same outcome, counts and 741,645 events other than rejections. None differs. Three were not compared, because the current walk hit a 1.5 s limit. |
| `hasGem, inVault, vaultLocked` at 700 iterations | 11.4 s before; 0.16 s for the prototype at 1,000 iterations |
| `inHall, vaultUnlocked, vaultLocked` at 1,000 iterations | 3.5 s; before, no return in about 4 minutes at 250 |
| Seed 62211, default options with its plan-length cap of 10 | plan in 6.7 s, 21,857 nodes created; before, no return in 120 s |
| Seed 62211 with `branchOverTiedConditions` | with no plan-length cap, `NodeLimitReached` after 381 expansions; with its cap of 10, still running at 50 s with 156,262 nodes created |
| Whole solve-rate fixture, planning time summed over worlds | 36 s at 500 iterations. At 1,000, 91 s with an earlier version of the prototype. |

The five test files that need `fast-check` were run apart from the rest and without the permission flags, because the copy reached its dependencies through a link.

## Risks / Trade-offs

- **[A check is wrong, and a valid node is lost]** → The corpus pins node counts. Each port also runs a property test that compares the walk with a plain one that completes every branch and then checks it, on random small regresses: the completed branches that survive must be equal, in order.
- **[The checks cost time on regresses that succeed]** → They run only where the substitution changes or a condition that could be supplied is kept. Each port compares its benchmarks before and after. .NET has little room: two benchmarks stand at about +35% of a +50% threshold after the last two changes.
- **[Time is still not bounded]** → Where many branches are valid, the created-node limit ends the call. A combination that no single condition or constraint settles can still be found late. The guide keeps telling hosts to set a timeout.
- **[A host relied on the number of rejections]** → The specs never promised one for each branch in so many words, but `planner.md` did. The release note says it.

## Migration Plan

Nothing to migrate in code. It ships as a fix in all three packages.
