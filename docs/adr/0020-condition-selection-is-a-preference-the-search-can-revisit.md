# 20. Condition selection is a preference the search can revisit

Date: 2026-12-27

## Status

Accepted. The proof has been reviewed (see Review below), and the design was measured before any
port was changed (change `revisit-condition-selection`, design D11). It amends [ADR-0008](0008-step-reuse-in-regression.md), decisions 3 and 5.

A dated section at the end extends the proof to declared limits. It changes no decision.

## Context

At each node the planner selects one open condition and creates children only for it. Regression
prepends steps, so the achiever of the selected condition becomes the last step of the remaining
plan. A plan whose last step achieves a different open condition has no node, and the search never
comes back to the choice.

The December 2026 audit ([report](../investigations/2026-12-planner-audit/report.md)) found this one
commitment behind every "search exhausted on a solvable goal" it traced. The forces in play:

- **Ordering rules have not fixed it.** The project answered each miss by adding a stage to the
  selection rule. Each stage cites one failing example, and none has a general argument behind it.
  An ordering rule cannot be right for every world.
- **Today's results are pinned.** Hosts and the shared corpus depend on the plan and the node count
  of problems the planner already solves.
- **Memory.** Scratch variants that kept every alternative on the open list peaked near 1.2 GB for a
  call that ran to the iteration limit, against about 100 MB today.
- **Exhaustion is not trusted.** `SearchExhausted` can be returned for a goal that has a plan, so a
  host cannot act on it.

The alternatives considered:

1. **Every open condition gets every move at every node.** It hits the node limit on
   `blocks-world-sussman`, which takes 17 nodes today, because it reaches each plan once for every
   order in which its conditions can be picked.
2. **One open list, with a cost penalty for each revisit.** The audit's best solve rate. Node counts
   move for problems that are solved today (19 times the nodes on one world), every alternative is
   held from the start, and the penalty is a constant with no argument behind it.
3. **The first pass keeps the whole iteration cap.** No result can move, but nothing improves where
   the first pass runs to the cap, which is what fetch-and-return does under default options.
4. **One search with a deferred open list and no restart.** No work is repeated, and every
   alternative is held in memory while the first part runs.
5. **Another selection stage.** Withdrawn on 2026-12-25: it gained goals only in the world it was
   designed against.

## Decision

We will make condition selection a preference that the search can revisit, in every port.

1. **Preferred conditions and alternatives.** The *preferred* conditions of a node are the ones the
   selection rule picks: one by default, the whole tied set under `branchOverTiedConditions`. They
   get their resolve and regress moves as before. Every other open condition is an *alternative*. An
   alternative gets regress moves only. Alternatives are visited in the canonical condition order,
   after the preferred conditions. Two copies of one condition are two positions, and the lower
   position comes first.
2. **The skip rule.** A regress branch of an alternative is skipped when it discharges a preferred
   condition, or an alternative that is visited earlier. Another selection already produces it.
   "Condition" here means a position in the node's open conditions, not a fact.
3. **Passes that widen.** A node's *revisit count* is the number of alternative moves on its path
   from the root. The search runs in passes whose limits on that count are 0, 1, 2 and then
   unbounded, cut short at `maxSelectionRevisits`. Each pass starts from the root with an empty open
   list. The passes share the iteration cap, as the planner design specifies. Up to its
   share of the cap, the first pass is the earlier search, node for node.
4. **When a call may report exhaustion.** Only when a pass has emptied its open list and either
   withheld no alternative or is the last pass. A pass withholds an alternative when the limit on
   the revisit count keeps it from trying the regress moves of one.
5. **The claim.** With `maxSelectionRevisits` unbounded, `SearchExhausted` means that the goal has no
   plan within `maxPlanLength`. It is stated exactly, and proved, below.
6. **The selection stages only order the search.** No stage decides whether a plan can be reached. A
   missed plan is not a reason to add or change a stage. A change to the order is accepted on the
   solve-rate measurement
   ([ADR-0018](0018-search-changes-are-judged-on-a-shared-solve-rate-measurement.md)).

### The claim

Let `s0` be the initial state and `G` the goal. A *plan* is a sequence `o1 … om` of ground instances
of registered schemas, each applicable in the state before it, starting from `s0`, such that one
ground substitution makes every condition of `G` hold in the final state. The state after `o` is
`(s − deletes(o)) ∪ adds(o)`.

> **Claim.** Let `m` be the length of some plan, with `m ≤ maxPlanLength` if that is set. With
> `maxSelectionRevisits` unbounded, if the planning call returns, it returns a plan, a tripped bound
> (iterations, created nodes, timeout, or cancellation), or `UngroundPlanStep`. It does not return
> `SearchExhausted`.

It is a claim about what is reachable. It does not say that a plan is found within any budget, that
the plan found is the cheapest, or that the search ends without a bound.

### The proof

**What it relies on.**

- (A1) *Unification.* If a ground substitution `σ` extends `θ` and makes two facts equal, then
  `unify` succeeds on them under `θ`, and `σ` extends its result. This is the most general unifier
  property. Facts are flat, so there is no occurs check to fail.
- (A2) *Freshness.* The variables of a standardized-apart schema appear nowhere else in the
  node: not in its conditions, its `θ`, its partial plan, or its nogoods.
- (A3) *The store* returns every fact of `s0` that matches a condition.
- (A4) *The discharge walk* produces, for each condition it visits, a branch for every add effect
  that unifies with it, up to equal substitutions, and the branch that keeps it. It gives up a
  partial branch only for one of the three reasons in the planner design's "Abandoning a branch
  early".
- (A5) *Costs and the heuristic* only order the open list. They drop no node. A host's own cost or
  heuristic function returns.

"`σ` extends `θ`" means that applying `θ` and then `σ` gives the same result as applying `σ`.

**Invariant.** Say that a sequence `π` of ground instances and a ground substitution `σ` *finish* a
node `N` when `π` can run from `s0`, ending in a state `s`, and

- (I1) `σ` extends the node's `θ`;
- (I2) every open condition of `N` holds in `s` under `σ`;
- (I3) no pending nogood `(d, n)` of `N` has `dσ = nσ`;
- (I4) the length of `N`'s partial plan plus the length of `π` is at most `m`; and
- (I5) if `π` is not empty, `N` has no protected condition.

(I5) is what makes the argument short. The proof follows a path that regresses while steps remain,
and resolves only when none do. So it never has to ask what a step does to a protected condition.

**Lemma.** Let `π` and `σ` finish `N`, and let `N` have an open condition. If `N` is expanded with
unbounded revisits, then either a shorter `π` finishes `N`, or `N` has a pushed child that some `π'`
and `σ'` finish, where `π'` is shorter than `π`, or `π'` and `π` are both empty and the child has one
open condition fewer. The one exception is a bound that trips during the expansion.

*Case 1: `π` is empty.* Then `s = s0`. Let `c` be a preferred condition; there is always one. By
(I2), `cσ` is a fact of `s0`. By (A3) and (A1) the resolve move matches it, giving a `θ'` that `σ`
extends. By (I3) no nogood is violated under `θ'`, because facts that are identical under `θ'` are
equal under `σ`. So the child is pushed. It has one open condition fewer, the same plan, and `π` and
`σ` finish it. (I5) does not apply, because `π` is empty.

*Case 2: `π = π'·o`, and `o` adds no open condition of `N` under `σ`.* Every open condition holds
after `o` and is not added by it, so it already held before `o`. So `π'` and `σ` finish `N`.

*Case 3: `π = π'·o`, and `o` adds some open condition.* Let `D` be the set of open conditions (as
positions, so that repeated facts count separately) that `o` adds under `σ`. Let `c` be a preferred
condition in `D` if there is one, and otherwise the first alternative in `D` in visiting order.
Consider the regress of `c` through the schema of which `o` is an instance.

- *The match.* By (A2), `σ` can be extended to `σ'` by sending the fresh variables of the schema to
  their values in `o`. Some add effect `e` has `eσ' = cσ`. By (A1), `unify(c, e, θ)` succeeds and
  `σ'` extends it.
- *The branch.* Follow the discharge walk: discharge each condition in `D` other than `c`, through an
  add effect that equals it under `σ'`, and keep every other condition. By (A1) and (A4) each of
  these choices is offered, and `σ'` extends the substitution after each. If two effects collapse to
  one branch, their substitutions are equal, and so it does not matter which is kept.
- *It is not abandoned.* A kept condition `k` holds in `s` and is not added by `o`, so `o` does not
  delete it: a deleted fact that is not added does not hold in `s`. So no delete effect equals `k`
  under `σ'`, and none is identical to `k` under a substitution that `σ'` extends. The same argument
  covers a condition still to visit that no add effect can supply, because it is not in `D`. No
  nogood of `N` is violated, by (I3).
- *It is not skipped.* If `c` is preferred, the skip rule does not apply. Otherwise no preferred
  condition is in `D`, and `c` is the first alternative in `D`. The branch discharges only conditions
  in `D`, so it discharges no preferred condition and no earlier alternative.
- *New nogoods hold.* Each pairs a delete effect with a kept condition, and these differ under `σ'`,
  as shown above. By (I5) there are no protected conditions to probe.
- *Its length is allowed.* By (I4) the partial plan has at most `m − 1` steps, so the child has at
  most `m ≤ maxPlanLength`.

So the child is pushed unless a bound trips. Its open conditions are the kept ones and the
preconditions of `o`. The kept ones held before `o`, because `o` does not add them. The preconditions
held before `o`, because `o` was applicable. So `π'` and `σ'` finish the child. It has no protected
condition, because `N` has none. ∎

**Proof of the claim.** The root holds the goal, an empty `θ`, no protected condition and no nogood,
so the given plan and its substitution finish it. Apply the lemma repeatedly. Each application
shortens `π`, or, once `π` is empty, removes an open condition. So there is a finite chain of pushed
nodes from the root to a node with no open condition: a solution node.

Suppose the call returned `SearchExhausted`. By decision 4 the pass that ended either withheld no
alternative or is the last pass. With `maxSelectionRevisits` unbounded the last pass has no limit, so
in both cases every node of that pass was expanded as if revisits were unbounded. Its open list
emptied, so every node it pushed was popped, and by induction along the chain the solution node was
too. If the solution grounds, the call returned a plan. If it does not, the call skipped it and
reports `UngroundPlanStep` on exhaustion
([ADR-0005](0005-bindable-parameters-and-ungrounded-plan-steps.md)). Both contradict
`SearchExhausted`. ∎

**Three things that follow.**

- *Alternatives need no resolve move.* The path resolves only when no step remains, and then the
  preferred condition always works.
- *The skip rule loses no descendant.* The proof never needs a skipped branch, so reach is not
  affected. More is true: a skipped branch of `c` that discharges an earlier condition `b` through
  effect `e'` has a counterpart in the regress of `b` through `e'` that discharges `c`. The two solve
  the same equations, so by (A1) their substitutions are equal up to variable names, and they have
  the same open conditions, the same protected conditions and the same nogoods. The counterpart's
  revisit count is no higher, because a preferred condition adds 0 and an alternative adds 1, so the
  remark also holds in a pass with a limit. If the counterpart is itself skipped, repeat the
  argument with a still earlier condition.
- *The claim holds for any selection rule* that prefers at least one open condition. That is why the
  stages only order the search.

**Soundness does not change.** Every node is still built by the same resolve and regress moves, with
the same probe and the same checks. The invariant is: for a ground `σ` that extends the node's `θ`
and violates none of its nogoods, running the node's partial plan from any state that satisfies its
open and protected conditions under `σ` reaches the goal. For a regress through `o`, take a state in
which the preconditions and the kept conditions hold. After `o`, the selected and discharged
conditions hold because `o` adds them, and the kept ones, protected ones included, hold because every
delete was probed against them. Nothing here asks which condition was selected.

### Review

The proof was reviewed on 2026-12-27 by the `logician` agent, separately from its author, against
the Rust port. The review **accepted it with corrections**, all of them to wording and unstated
assumptions, and they are made above. It also found that the pass schedule did not cover a call with
no iteration cap; the design now does.

The review tested the argument with a scratch search and a separate brute-force forward search, on
random worlds of two or three constants:

- 4,956 solvable worlds that needed a plan: none was reported exhausted and no returned plan was
  invalid. A bound tripped in 174 of the calls, which decides nothing.
- The lemma: 2,116,660 brute-force plans, each covered by a solution node of the search.
- The skip rule: 8,354,741 skipped branches, each with an equal sibling up to variable names.
- Broken variants were caught. Without alternatives, 41 worlds were wrongly reported exhausted;
  skipping on any other open condition gave 4, and trying only the first alternative 12.

The worlds are tiny, so the runs support the proof and do not replace it. Assumptions A1 to A5 were
checked against the Rust code only; the shared corpus and the solve-rate worlds hold the other ports
to the same behaviour.

## Consequences

**Positive:**

- With unbounded revisits a host can act on `SearchExhausted`: the goal has no plan within the length
  bound.
- Fetch-and-return and consume-and-restore, the two common idioms the search used to miss, are within
  reach under default options.
- A problem that the first pass solves keeps its plan and its node count.
- The selection rule stops growing.

**Negative / risks:**

- **An unsolvable goal takes longer to report**, and can trip a bound where it used to exhaust. A
  host that wants the earlier behaviour sets `maxSelectionRevisits` to 0.
- **The first pass gets only a share of the iteration cap.** A problem that needs more than that
  share is found by a later pass, or not at all.
- **Later passes repeat the work of earlier ones.** The shares bound the repetition.
- **The claim is about reach, not about cost.** Worlds of movement and carrying still commonly run to
  a bound.
- **The proof binds later changes.** One that drops a node for a new reason, such as detecting
  repeated states, must show that the lemma still holds.
- **`branchOverTiedConditions` no longer decides reach.** It stays, as a way to change the order.

## Amendment (2026-12-28): a node whose conditions break a declared limit is dropped

[ADR-0017](0017-trusted-model-declarations.md) lets a model state limits. The change
`declared-limits` makes backward regression drop a candidate whose conditions break one: its open and
its protected conditions together, under its substitution. This is a new reason to drop a node, so
the proof has to be repeated for it. No decision of this ADR changes.

**What it relies on**, besides A1 to A5:

- (A6) *The limits are true.* In every state that a sequence of ground instances, each applicable in
  turn, reaches from `s0`, each limit holds. The instances range over all constants, also those that
  the model does not name. It is enough that this is so for sequences of at most `m` steps.
- (A7) *The test does not err towards dropping.* If the test reports that conditions `C` break a limit
  under `θ`, then for every ground `σ` that extends `θ`, the set `Cσ` holds more distinct facts that
  match the limit's patterns under one key value than its count allows.

**(A7) holds for the test of the planner design.** Let `σ` be ground and extend `θ`. A condition is an
instance of a pattern when one assignment `μ` of terms to the pattern's variables makes the pattern
equal to the condition under `θ`. The condition's own variables are not bound by this. Then `μ`
followed by `σ` makes the pattern equal to the ground fact, so the fact matches. It gives each key
variable the value under `σ` of the term that faces it. The members of a group have identical terms
there, so the facts of one group match under one key value. Two conditions with another functor or
arity, or with different constants in one place, are different facts under every `σ`. The conditions
kept in a group differ in this way pair by pair, so their facts are pairwise distinct, and a group
larger than the count is more facts than the limit allows. ∎ Nothing in this depends on the order of
the walk, on which conditions a group left out, or on how many groups a condition joins. Those decide
only which breaches are missed.

**The lemma still holds.** Its proof ends by showing that `π'` and `σ'` finish the child. Let `t` be
the state in which `π'` ends. By (I2) every open condition of the child holds in `t` under `σ'`. By
(I5) the child has a protected condition only when `π'` is empty. Then `t = s0`, and the condition was
matched to a fact of `s0` under a substitution that `σ'` extends, so it holds in `t` too. So `t` holds
all the conditions that are tested. `t` is reached from `s0` by `π'`, so by (A6) it breaks no limit,
and by (A7) the test reports nothing. The child is pushed as before. In case 2 no child is made, and
the same `N` is used again. The root is tested as the goal, before the search: a given plan makes the
goal hold in a reachable state, so the same argument applies to it. ∎

**The claim follows as before, with (A6) added to it.** A pass whose open list is empty and which
withheld nothing expanded every node it pushed as if revisits were unbounded, and the chain of the
proof is made of pushed nodes. A dropped node withholds nothing, so a pass can now end in exhaustion
where it would have given way to a wider one. That is right for the same reason.

**More is true: no node above a valid solution is dropped, on any path.** The lemma follows one path,
which resolves only when no step remains. A search takes others, on which a condition is matched to a
start fact while steps are still to come. Take any solution node whose plan is ground, with its final
substitution `σ`. For each node `N` on its path, let `t_N` be the state just before `N`'s partial plan
in the solution's plan. Then every open and every protected condition of `N` holds in `t_N` under `σ`.
The proof goes from the solution up to the root.

- *The solution node* has no open condition, and its protected ones are facts of `s0`, which is its
  `t_N`.
- *Above a resolve.* The state is the same. The condition that was matched is protected in the child,
  so it holds there.
- *Above a regress through `o`.* The child's conditions hold in the state before `o`, and `o` turns
  that state into `t_N`. The selected condition and every discharged one, open or protected, equals an
  add effect of `o` under `σ`, so it holds after `o`. Every other condition of `N`, open or protected,
  was kept, so it held before `o`. Each delete effect of `o` was probed against it, and a pair that
  could become one fact was recorded as a nogood. A nogood settled later cannot be violated by `σ`, and
  a ground solution carries none that is pending. So `o` does not delete the condition, and it holds in
  `t_N`.

The state `t_N` lies on a valid plan, so by (A6) and (A7) the test reports nothing for `N`. ∎ It
follows that a pass with a limit of `r` revisits holds exactly the ground solutions it held without the
drop. The selected conditions, the alternatives and the revisit counts of a node depend on the node and
not on its siblings, so they do not change.

**The skip rule.** A skipped branch has a counterpart with the same conditions up to variable names.
The test can answer differently for the two, because the walk orders variables by name. This is
harmless: a counterpart that is dropped has no valid completion, and so neither has the skipped branch.

**Unground solutions.** A solution with a free parameter stands for its groundings. If one of its
ancestors is dropped, every grounding of it that is a plan would pass through a state that breaks a
true limit, so there is none. A call can then report `SearchExhausted` where it reported
`UngroundPlanStep`, and by (A6) that is the better answer. If a limit is true only for the constants
the model names, it is not: the plan may need a value that nothing names, and the host is told that
there is no plan at all.

**What it does to the bounds.** Take true limits and a call with no created-node limit, no timeout and
no cancellation. If it returned a plan or `SearchExhausted`, it still does, and expands no more nodes.
Within a pass the nodes that remain are popped in the order they had, and no ground solution is among
the dropped ones, so the pass that solved the goal is reached with at least as many iterations left, or
the goal is solved before it. **The created-node limit is excepted.** A first pass that no longer wastes
its share on dropped nodes can spend it on nodes with many more children, and reach that limit before a
wider pass starts. The review built a world of 4 reachable states where this loses a plan under default
bounds. Under an iteration cap of 1,000 or less it cannot happen, because the first pass has the whole
cap.

**Soundness does not change**, whether the limits are true or false. A drop only leaves out a node. The
invariant above is about the moves that built a node, not about its siblings.

### Review of the amendment

The `logician` agent wrote this argument on 2026-12-28 while reviewing the drop rule, which its author
had only sketched. It found no counterexample to the rule. It corrected three statements around it: the
test can miss a breach at a count of 1 too, a true limit has to hold for unnamed values, and the
created-node limit is excepted, as above. Its runs used a copy of the TypeScript search:

- *The test:* 878,353 random sets of conditions against every grounding over six constants. It
  reported 29,169 breaches, none of them avoidable. Six deliberately wrong tests were all caught.
- *Ancestors of solutions:* 2,269,123 ancestors of 378,028 ground solutions on random worlds. Every
  condition held in the state the argument gives, and none was dropped.
- *Dropped nodes:* 46,752 of 3,345,933 were compared with every reachable state. None could hold.
- *Whole calls:* 10,921 goals with and without true limits. No plan was lost except where a call hit
  the created-node limit or the clock, and no solvable goal was reported exhausted.

The worlds have two or three constants and at most four operators, so again the runs support the proof
and do not replace it.
