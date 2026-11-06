# Proposal: Planner Completeness Audit Follow-ups

> Follows `regression-completeness-step-reuse` (formerly Epic 14, ADR-0008) and
> `complete-clobber-check-disequality-constraints` (formerly Epic 16, ADR-0009), whose rules this
> change corrects. Relies on ADR-0001, ADR-0002, ADR-0004, ADR-0005, ADR-0006; **amends ADR-0008**
> (decision 1's free-match rule and its "strict subset" claim; decision 8's supersession marker)
> and **amends ADR-0009** (the add-wins exemption's reach). No new ADR: neither fix departs from
> ADR-0001's architecture, and both ADRs already carry dated amendment sections.

## Why

An audit of the step-reuse and nogood rules on 2026-11-04 (formal argument plus a differential
fuzz of about 54,000 random domains against brute-force forward search, in Rust, and re-runs in
TypeScript) found no soundness defect and no port deviating from `docs/designs/planner.md`, but
two **completeness defects in the design rules themselves**, shared by all three ports because
all three implement the design faithfully:

- **F1 — a free-match discharge can lose a plan.** ADR-0008 decision 1 says a discharge that adds
  no bindings "strictly dominates" the not-discharged alternative, and that the pre-ADR-0008
  search tree "is a strict subset of the new one". Under ADR-0005's groundness rule both claims
  are false: the open condition left behind can be what a *later* regress binds a parameter
  against. Schemas `Mk` (precondition `k`; adds `g`, `h(a)`) and `Sx(?x)` (adds `h(?x)`, `k`) with
  goal `[g, h(a)]` return `UngroundPlanStep` after 3 nodes in every port, although `Sx(a), Mk` is
  valid and the pre-ADR-0008 planner found it. The fuzz puts the loss at about 0.1% of solvable
  random domains; it is the only class of plan the planner used to find and no longer does.
- **F2 — a protected condition the same step deletes and re-adds is pruned.** ADR-0009's add-wins
  exemption excludes a delete from probing only against conditions the instance *discharges*, and
  discharge covers only open conditions. A protected condition the step both deletes and re-adds
  is probed, found identical, and the branch pruned, although `(state − deletes) ∪ adds` leaves it
  true. Facts `{p(a), fuel}`, schemas `Refresh` (precondition `fuel`; adds `p(a)`, `q`; deletes
  `p(a)`, `fuel`) and `Op1` (precondition `q`; adds `s`), goal `[p(a), s]` return `SearchExhausted`
  in every port although `Refresh, Op1` is valid. A binding variant (adds `p(?y)`, deletes `p(a)`,
  `?y` forced to `a` one move later) fails the same way and defeats the obvious "skip protected
  facts identical to an add" patch.

The same audit, taken from a typical host author's seat, found that the documented
completeness boundary is far wider in practice than the documents suggest, and that several
user-facing documents still contradict the API contract:

- **Selection commitment** (Completeness Boundary class 3) is presented through one abstract
  `Mark/ready` case. It is hit by the most common GOAP idioms: fetch-and-return (`Walk(?x, ?y)`
  deletes `at(?x)`; goal `[has(item), at(home)]` on a three-node acyclic map) runs to the
  20,000-node cap after 45 s in TypeScript although a three-step plan exists, and
  consume-and-restore (`Use` deletes `key`, `Return` re-adds it, `Op2` needs `item` and `key`;
  single-condition goal `[done]`) exhausts in 2 nodes. An unrelated second achiever flips both to
  success. The diagnostics are indistinguishable from an unsolvable goal.
- **`SearchExhausted` is still called proof of absence** in `docs/guide/tutorials/04-performance-controls.md`,
  `docs/guide/performance.md`, the `FailurePaths` example's comments, and the TypeScript README's
  copy-paste quick start ("No plan exists for this goal."), while the API doc comments in all three
  ports say the opposite. ADR-0008 decision 8 still reads in the present tense with no marker that
  ADR-0009 discharged it. Tutorial 02 and `planner.md` line 89 still promise "A*'s optimality
  guarantee" where the spec says near-optimal. The `branchOverTiedConditions` cost figures disagree
  between the guides (`blocks-world-sussman` 17 → 730) and the option doc comments (12 → 395).
- The default iteration cap is a node cap, not a time cap, and no first example shows a timeout;
  on cyclic or class-3 goals one call blocks for seconds to tens of seconds.

Why now: the two defects are regressions or gaps introduced by the last two algorithm changes, the
corpus does not yet pin either, and the stale wording actively misleads a reader who reaches the
guides before the API docs.

## What Changes

### Feature: Every discharge is a fork (fixes F1)

- The discharge walk no longer distinguishes free matches from binding matches when deciding
  whether to fork. For every remaining condition and every add effect of the instance that unifies
  with it, the planner produces the discharged branch **and** keeps a not-discharged branch. The
  free match keeps its place first in push order, and the per-condition collapse of effects that
  yield the same substitution is unchanged.
- The pre-ADR-0008 search tree is again a subset of the planner's: every plan the planner found
  before step reuse is reachable, and the design's dominance claim is corrected to say what is
  actually true (the discharged child is a relaxation of the not-discharged one, which does not
  make it reach every plan the kept child reaches under ADR-0005).
- **BREAKING for pinned node counts only**: extra children receive push-order sequence numbers, so
  some `nodesExpanded` pins move. Returned plans do not change except where a previously lost
  plan is recovered. Every moved pin is explained in the change, as `complete-clobber-check-disequality-constraints` did.

### Feature: The discharge walk covers protected conditions (fixes F2)

- A protected condition that an add effect of the instance unifies with is walked like an open
  one: the discharged branch removes it from `protected` (the step now supplies it, so the initial
  state's copy no longer needs guarding) and exempts it from the clobber probe; the not-discharged
  branch keeps it protected and probes it as today.
- The probe set becomes `(open − selected − discharged) ∪ (protected − discharged)`, under the
  substitution that results from every discharge, so a self-refreshing step is never pruned for
  re-adding what it deletes, whether the condition was open or protected and whether the add is
  ground or binds a variable.

### Feature: Corpus pins for the recovered plans and the widened boundary

- New `Soundness/` cases pin F1 (`Sx(a), Mk`), F2 (`Refresh, Op1`), and F2's binding variant, each
  with the ablation that makes it fail (drop the kept branch; restore the open-only exemption).
- New `Domains/` cases pin the fetch-and-return and consume-and-restore selection-commitment
  misses at their current outcomes, so the widened boundary is data rather than prose, and so a
  later change that lifts selection commitment flips a pinned expectation instead of silently
  changing behavior.
- Every existing `nodesExpanded` pin that moves is re-pinned in the same task as the behavior
  change, with the before-and-after table in the task record.

### Feature: Contract documents say what the planner does

- `docs/designs/planner.md`: Step Reuse rewrites the dominance paragraph and the "strict subset"
  sentence; The Clobber Check rule 1 states the new probe set and the protected-discharge rule;
  Push order states where the not-discharged branch sits (after the binding forks, which is what
  all three ports already do and the design never said); Completeness Boundary gains the
  fetch-and-return and consume-and-restore examples under class 3 and the practical workarounds
  (plan sub-goals in sequence and replan from the resulting state; drop a delete the model does
  not need; add a second achiever); line 89 loses "A*'s optimality guarantee".
- ADR-0008: a dated amendment corrects decision 1 and marks decision 8 superseded by ADR-0009.
  ADR-0009: a dated amendment extends the add-wins exemption to protected conditions.
- `docs/guide/`, the READMEs, the `FailurePaths` example, and the TypeScript quick-start snippet
  stop calling `SearchExhausted` proof of absence; tutorial 04's failure table gains
  `UngroundPlanStep`; the first example in each README and the quick-start shows a timeout and
  says the default cap is a node cap; tutorial 02 says near-optimal and says the regress-time cost
  estimate is never re-validated; the `branchOverTiedConditions` node figures are re-measured and
  made identical in the guides, `planner.md`, and the three option doc comments; the
  `UngroundPlanStep` doc comments and `concepts.md` state the remedy (pass a ground goal, or bind
  the parameter through a precondition a state fact can match); the `Planner` class remarks in
  .NET and the Rust README's "Epic 01–06 scope" line are brought current.

### Feature: Cross-port alignment of the solution-node invariant

- The "no pending nogood at a groundable solution" check is a debug-only assertion in .NET and
  Rust but an unconditional `throw` in TypeScript — the one place `plan()` can throw for a host.
  TypeScript aligns with the design's "defect check in debug builds, never a `PlanningFailure`":
  the check runs only under the test suite, never in a consumer's process.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `regressive-planning`: every discharge (free or binding, open or protected) is a fork; the clobber
  probe set excludes discharged protected conditions; push order places the not-discharged branch
  after the binding forks; the stated completeness boundary names the ordinary domains that hit
  selection commitment and the workarounds; user-facing text may not describe exhaustion as proof
  of absence or plans as optimal.
- `scenario-corpus`: pins for the F1 and F2 recoveries with ablations, pins for the widened
  selection-commitment boundary, and the moved node counts.
- `dotnet-distribution`: the quick start shows a timeout and the tutorials' failure table and
  optimality wording match the planner contract.
- `typescript-implementation`: the README quick start's `searchExhausted` branch matches the
  contract, and the planner never throws for a host on the solution-node invariant.

## Impact

- Planner cores in all three ports: `dotnet/src/PlanT/Planning/Planner.cs` (`EnumerateDischarges`,
  `ProbeClobbers`, `RegressMove`), `rust/crates/plant-planner/src/planner.rs` (discharge
  enumeration, `probe_clobbers`, `regress_move`), `typescript/src/planner/planner.ts` (the same
  three), plus their step-reuse and clobber unit tests. The unification and fact-store layers are
  untouched.
- `corpus/`: new `Soundness/` and `Domains/` cases; re-pinned `nodesExpanded` values; `FORMAT.md`
  only if a new expectation shape is needed (none is expected).
- `docs/designs/planner.md`, ADR-0008 and ADR-0009 amendments, `docs/guide/` (concepts,
  performance, quick-start, tutorials 02 and 04), the three READMEs, `dotnet/examples/PlanT.Examples.FailurePaths`,
  option and failure-kind doc comments in all three ports.
- Rust differential fuzz (`differential_fuzz.rs`): its asserted solve floor rises by the recovered
  domains; the test is re-baselined, not loosened.
- Benchmarks: the extra not-discharged children are pushed but rarely popped; the no-regression-in-
  the-common-case ruling from ADR-0009 applies and is measured in the change.

## Out of Scope

- **Lifting selection commitment** (branching over which condition to achieve last, or a
  backtracking selection rule). ADR-0008 measured branching over every open condition at a 10× to
  100× node increase and rejected it; a targeted alternative (fork on the clobbered condition when
  a kept-open condition is what prunes a branch) is a separate design question with its own ADR.
  This change pins the boundary and documents it; it does not move it.
- A diagnostic hint that distinguishes a selection-commitment exhaustion from an unsolvable goal.
  Worth a follow-up; it changes the diagnostics contract.
- Making the heuristic admissible, or re-validating the regress-time cost estimate against the
  ground cost. Documented as near-optimal; unchanged.
- Renaming `corpus/Soundness/clobber-conservative-prune.json` or the historically named
  `PlannerClobberTests.Plan_ConservativeCase_…` / `nogood_test.ts` "clobber-conservative-prune"
  tests; their descriptions already say what they pin.
- Any change to the TypeScript `maxIterations: null` vs `undefined` convention.
- Wall-clock checks inside a single node expansion.
