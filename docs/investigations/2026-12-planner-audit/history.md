# PlanT planner: documentary history of the algorithm

Read-only archaeology, written 2026-12-24. Sources: `docs/adr/0001, 0005, 0008, 0009`,
`docs/designs/planner.md` (lines 142–500), the five archived OpenSpec changes named in the brief,
the uncommitted `openspec/changes/look-ahead-tie-break/`, `openspec/specs/regressive-planning/spec.md`,
`corpus/`, `docs/guide/concepts.md` (boundary section only), and `git log` / `git show` for the files
named. Nothing in the repository was modified.

Conventions. "Epic 04/12/14/16" are the archived changes `2026-07-07-regressive-planner`,
`2026-09-15-post-port-hardening`, `2026-09-21-regression-completeness-step-reuse`,
`2026-09-24-complete-clobber-check-disequality-constraints`. "Audit" is
`2026-11-06-planner-completeness-audit-followups`. `A/` abbreviates `openspec/changes/archive/`.
Line numbers are for the files as they stand on `main` at `09ee858`.

Two limits on this record:
- PRs are squash-merged, so git shows one commit per epic. Dates of amendments inside an epic come
  from the documents' own text, not from commits.
- Spikes are repeatedly described as "not committed" or "reverted after measuring"
  (`A/2026-09-21-…/design.md:68`, `docs/adr/0009…:37`, `A/2026-11-06-…/design.md:212`). Their numbers
  cannot be re-derived from history; only the committed fuzz harness
  (`rust/crates/plant-planner/tests/differential_fuzz.rs`) can be re-run.

---

## 1. Timeline

| # | Date | Change / ADR | Failing example that triggered it | What it added to the search | Earlier claim it retracted or contradicted |
|---|---|---|---|---|---|
| 0 | 2026-07-04 (ADR-0001); design 2026-07-06; archived 2026-07-07; Rust core `8288b00` 2026-08-03 | ADR-0001 + Epic 04 `regressive-planner` (baseline) | none (first design) | Node `{open, protected, θ, plan, g, sequence}`; moves **resolve** and **regress**; clobber check = prune if a delete *unifies* with anything in `(open − c) ∪ protected`; selection = fewest candidates (functor/arity bucket count, "an upper bound, not an exact match count"), ties to first in list; `h` = open conditions unsatisfiable in `s0`; bounds `maxIterations` (20,000), `timeout`, `maxPlanLength`; four failure kinds; already-satisfied fast path; no closed set | — |
| 1 | ADR dated 2026-08-04; merged 2026-09-15 (`af1f22c`) | ADR-0005 / Epic 12 `post-port-hardening` | `Clean(?spot, ?dirt)` (`?dirt` only in delete list) "panics at extraction"; `Explore(?to)` vs goal `visited(?somewhere)` "still panics" (`docs/adr/0005…:18, 32`) | Registration rule `UnbindableParameter` (bindable set = preconditions ∪ adds); fifth failure kind `UngroundPlanStep` with `ungrounded` payload; four-stage groundness check at a solution node | Epic 04 design decision 8: "Solution extraction asserts groundness as an invariant, not a runtime check… `TryGround` failure at extraction is therefore a planner bug" (`A/2026-07-07-regressive-planner/design.md:221-226`). ADR-0005: "an unground solution step was treated as evidence of a planner bug, and is now understood to be a residual, caller-reachable case" (`:75-76`) |
| 2 | 2026-09-15 (in-place amendment, same epic) | ADR-0005 amendment | `Explore(?x)` cost 1 vs groundable `VisitKnown(?x)` cost 5, goal `visited(?s)`: "the cheaper unground `Explore` solution is popped first and the call fails" (`A/2026-09-15-…/design.md:161-165`) | Unground solution node is **skipped** and the search continues; `UngroundPlanStep` returned only on exhaustion after ≥1 skip; first skipped node supplies the payload and diagnostics | ADR-0005 as first written: "extraction returned the failure on the first solution node that did not ground. That made the search incomplete" (`docs/adr/0005…:80-81`). Also Epic 12's own non-goal "Any change to the search algorithm", amended the same day (`A/2026-09-15-…/design.md:36-39`) |
| 3 | ADR dated 2026-09-17; merged 2026-09-21 (`4546b8f`) | ADR-0008 / Epic 14 `regression-completeness-step-reuse` | Woodcutter `[hasFirewood, felled(tree7)]` "returns `SearchExhausted` after three node expansions" (`docs/adr/0008…:21-22`); the reversed goal behaves differently | **Discharge walk** (step reuse) over remaining open conditions; **binding-discharge fork**; **free-match no-fork** rule; **duplicate-effect collapse**; **add-wins exemption** (deletes not probed against discharged conditions); probe under post-discharge θ″; selection stages **consumer-first**, **destroyers-first**, **canonical order** with three tables `needs/supplies/destroys`; option **`branchOverTiedConditions`**; `closestGoalSet` in canonical order | Positional tie-breaking: "A guarantee that depends on goal-list order is not a guarantee" (`:32-33`). The baseline's regress ("replaces only the selected condition"). Admits the selection swap is lossy: `[hasFirewood, felled(tree7), hasAxe]` "succeeded in 3 of its 6 orderings before and fails in all 6 under the default rule" (`A/2026-09-21-…/design.md:296-297`) |
| 3a | inside Epic 14, before merge | (same) | `Act(?y)` adding `p(a)`, `p(?y)`; `MakeZed`/`MakeAlpha`; a schema with two add effects giving the same θ″ | free+binding forks made independent; destroyers-first stage; duplicate collapse | The epic's own first implementation: "The last four pin defects this epic actually shipped and had to fix, each of which the corpus as it stood could not see" (`A/2026-09-21-…/design.md:349-350`) |
| 4 | 2026-09-18 (two ADR-0008 amendments) | measurement and enforcement audit | three-schema worked trace slower by "+26%… and +55%" in two sessions | none (tables built lazily instead of eagerly) | Decision 9/10: "A whole-epic audit found decisions 9 and 10 claim more enforcement than exists" (`docs/adr/0008…:188-189`); node-count gate "was a discipline this epic applied by hand… not an automated regression test" (`:190-191`). Residual cost "is not accepted as understood" (`:184`) |
| 5 | ADR dated 2026-09-23; merged 2026-09-24 (`96cf40c`) | ADR-0009 / Epic 16 `complete-clobber-check-disequality-constraints` | Woodcutter `[hasFirewood, mature(tree7)]`: "every route is pruned… returns `SearchExhausted` on a solvable goal" (`docs/adr/0009…:14-19`); multi-argument `Cut(?x, ?y)` / `link(a, b)` | New node field **`nogoods`** (Rust: side table keyed by sequence number); **three-way clobber probe** (no unify / identical → prune / else record `Nogood(deleted, needed)`); **checking rule** at every child (violated / settled / pending); debug-only "no pending nogood at a groundable solution" assertion; **push order** becomes contract; corpus `nodesExpanded` pins under eleven orderings; committed differential fuzz; "Completeness Boundary" section with three named classes | Baseline: "Prune-on-unifiable is *sound but conservative*… The complete alternative — carrying disequality constraints… is deliberately out of scope for v1" (planner.md at `4546b8f^`, line 146). ADR-0008 decision 8 ("knowingly left in place") marked superseded. ADR-0008 decision 3 "half right" (`docs/adr/0008…:211-215`). Epic 14's attribution of `selection-loses-order-independent-plan`: "That was wrong." (`A/2026-09-24-…/design.md:88`). Epic 14's untested prediction: "That claim was never run." (`A/2026-09-24-…/proposal.md:130`). Rationale for the binding fork replaced: "that justification no longer applies, but the fork is still necessary for a different, measured reason" (`docs/adr/0009…:175-176`). The design spike's "flat within this box's noise" on no-constraint workloads: the first committed measurement found "the opposite of what the design's uncommitted spike found" (`:275-276`) |
| 6 | 2026-09-23 (ADR-0009 amendment, before epic closed) | duplicate nogoods | Unsolvable two-schema domain (`S0`, `S2(?x)`, goal `p2(c)`) "that exhausted after 2 nodes before Epic 16"; after: "Rust release, 40/80/160 nodes at 0.26 s / 4.9 s / 61 s" (`docs/adr/0009…:509-531`) | **Duplicate-dropping** in the checking rule (one nogood per equivalence class under θ); host guidance to set `Timeout`/`MaxPlanLength` | The generality of ADR-0009's own fixed-depth cost figures: "they do not characterize the depth-dependent per-node cost this amendment records" (`:586-589`). |
| 7 | 2026-09-23 (ADR-0009 amendment, PR review) | probe identity test | per-probe `Substitution::len()` cost | `Substitution::shares_chain_with` added to the unification crate (efficiency only) | "This supersedes the Epic 16 design's statement that the unification engine gains nothing: it gains this one method" (`docs/adr/0009…:604-605`) |
| 8 | audit 2026-11-04; merged 2026-11-06 (`89392e5`) | Audit follow-ups; amendments to ADR-0008 and ADR-0009 | **F1** `Mk`/`Sx(?x)`, goal `[g, h(a)]` → `UngroundPlanStep` after 3 nodes; **F2** `Refresh` (deletes and re-adds protected `p(a)`) → `SearchExhausted`, and binding twin `Refresh2(?y)`; plus fetch-and-return and consume-and-restore idioms | **Every discharge forks** (kept branch always present, pushed last); **protected conditions join the discharge walk**; probe set becomes `(open − selected − discharged) ∪ (protected − discharged)`; five new corpus pins (two pin limitations) | ADR-0008 decision 1: "free and strictly dominating" (`docs/adr/0008…:76`) and "the discharge rule can only add reachable plans, never remove one" (`:92-93`). Amendment: both "are wrong under ADR-0005's groundness rule… Relaxation does not preserve groundability" (`:233-241`). ADR-0009 decision 3's probe set "is replaced" (`docs/adr/0009…:620-622`). Guides calling exhaustion proof of absence: "`SearchExhausted` is still called proof of absence" (`A/2026-11-06-…/proposal.md:47`) |
| 9 | 2026-12-22 (`cb1ae2a`) | ADR-0014 search observer | none (tooling need) | Option `observer`; six event kinds; three rejection reasons. No search rule changes | ADR-0009 decision 2 "A nogood is never rendered, never shown to a user" — amended: an observer "is told the one fact behind a rejection" (`docs/adr/0009…:67-70`) |
| 10 | in flight, uncommitted (working tree, 2026-12-24) | `look-ahead-tie-break` (would amend ADR-0008 decision 3) | Visualizer lumberjack world, `cabinRepaired, firewood(?t)` "fails although one `TakeAxe` and two chops are enough"; "Of 235 small goals… 85 fail today" (`openspec/changes/look-ahead-tie-break/proposal.md:10-22`) | Two derived relations `needs⁺`, `usesUp`; stage 2 gains a "used-up" exception; **new stage 3** (whole-chain consumer-first); selection becomes five stages | ADR-0008 decision 3's consumer-first rule: "the rule that picks it has two faults" (`proposal.md:13`). Also contradicts its own first draft: "The first row is what this change was originally going to propose" (`design.md:106-107`). Knowingly removes plans: "a few goals that plan today will stop planning" (`proposal.md:34`) |

Document-only events, for completeness: `20f03ab` 2026-11-04 (epics → OpenSpec migration),
`4b534fa` 2026-12-21 (two spec requirements split).

---

## 2. Inventory of moving parts today

"General" = the record gives an argument that does not depend on a particular domain (a proof sketch
or stated invariant). "Example" = the record justifies it by a named counterexample and/or counts on
generated worlds.

### Node and moves

| Part | Introduced | Justification in the record |
|---|---|---|
| Node fields `open`, `protected`, `θ`, `plan`, `g` (+ push sequence) | Epic 04 | Design by fiat; no invariant stated at the time. The first written regression invariant appears in the Audit: "every kept open condition and every protected condition must hold in the state immediately after `o`" (`A/2026-11-06-…/design.md:22-25`, attributed to a "logician report") |
| Node field `nogoods` | ADR-0009 | General (monotonicity, decision 5) |
| Resolve move (`open → protected`) | Epic 04 | Not argued; stated |
| Regress move (prepend instance, add preconditions) | Epic 04 | Not argued; stated |
| One condition selected per node; only its achievers are branched on | Epic 04 | Efficiency analogy only: "shrinks branching the same way most-constrained-variable ordering does in CSP solving" (planner.md:364). No completeness argument found |
| No closed set / cycle detection | Epic 04 non-goal | "no cheap identity test… Revisit only with… profiling evidence" (`A/2026-07-07-…/design.md:39-41`); later "deferred by decision" (planner.md:432-433) |
| Already-satisfied fast path (zero nodes) | Epic 04 decision 9; pinned Epic 12 | Trivial |

### Step reuse (discharge walk)

| Part | Introduced | Justification |
|---|---|---|
| Walk remaining open conditions in canonical order, discharging what the instance also adds | ADR-0008 d.1 | Example (woodcutter) |
| Binding-introducing discharge forks (discharged / kept) | ADR-0008 d.1 | Example: `Make(?y)`, goal `[p(?x), q(a)]` (greedy discharge "introduces a new completeness loss", `docs/adr/0008…:48-52`) |
| A free match does not suppress other add effects' binding forks | Epic 14 (shipped defect, fixed in-epic) | Example `Act(?y)` + fuzz ablation: "lost 15 plans… for a saving of only 1.2% of nodes" (`docs/adr/0009…:176-178`). Its stated reason changed between ADR-0008 and ADR-0009 |
| A free match also keeps the not-discharged branch ("every discharge is a fork") | Audit, 2026-11-06 | Example `Mk`/`Sx` + fuzz ("about 0.1% of solvable random domains"). A general explanation is given for why the old rule failed ("the kept condition is also a binding site") and a general subset argument for the new rule (planner.md:212) |
| Duplicate-effect collapse (same θ″ for same `c′`) | Epic 14 (shipped defect, fixed in-epic) | Asserted "purely an efficiency property" (planner.md:204); no corpus observable can detect it, by the design's own statement |
| Protected conditions join the walk | Audit, 2026-11-06 | Both: examples `Refresh`, `Refresh2`; general soundness argument ("Why it is sound", `docs/adr/0009…:644-654`) |
| Kept branch retained for protected matches too | Audit | General, by reference to the binding-site argument |

### Clobber check

| Part | Introduced | Justification |
|---|---|---|
| Probe each delete against still-needed conditions | Epic 04 | General (soundness by construction) |
| Add-wins exemption for discharged open conditions | ADR-0008 d.2 | General: `result = (state − deletes) ∪ adds`; example `Refresh(?x)` |
| Add-wins exemption extended to protected | ADR-0009 amendment 2026-11-04 | Example (F2) + general argument |
| Probe under post-discharge θ″ | ADR-0008 d.2 | General ("a more-bound substitution produces fewer false unifications") |
| Three-way probe; identical → prune, unifiable → nogood | ADR-0009 d.3 | General |
| Nogood = fact pair (negated MGU), not per-argument disequalities | ADR-0009 d.2 | General + example `Cut(a, c)` |
| Checking rule at resolve, regress, discharge; settled/violated/pending | ADR-0009 d.4–5 | General: "Monotonicity is the soundness argument" |
| Duplicate-dropping | ADR-0009 amendment 2026-09-23 | General argument, but introduced after a measured blow-up |
| No pending nogood at a groundable solution (debug assertion) | ADR-0009 d.5 | General |
| "No constraint, no change" (rule 6) | ADR-0009 | General for node counts; wall-clock needed "two Rust fixes and a drift-corrected re-measurement" (`docs/adr/0009…:694-695`) |

### Condition selection (four stages today; five if the in-flight change lands)

| Stage | Introduced | Justification |
|---|---|---|
| 1. Fewest candidates (functor/arity count of facts + add effects) | Epic 04 | CSP analogy; documented "as approximate". Later named as the proximate cause of boundary class 3 (planner.md:486) |
| 2. Consumer-first (`needs`/`supplies`, one hop, functor/arity level) | ADR-0008 d.3 | Example + corpus node counts. "The rule is a discriminator, not a guarantee" (`docs/adr/0008…:116`) |
| 3. Destroyers-first (`destroys`) | Epic 14 (shipped defect, fixed in-epic) | Single example: `MakeZed`/`MakeAlpha`, goal `[zed, alpha]` |
| 4. Canonical structural order | ADR-0008 d.4 | General (determinism, cross-language ordering) |
| Why stage 2 precedes stage 3 | — | **Not found** for ADR-0008. In flight, stage order is chosen from a five-row table on generated worlds (`look-ahead-tie-break/design.md:95-104`) |
| In flight: used-up exception in stage 2; whole-chain stage (`needs⁺`, `usesUp`) | uncommitted | Example (lumberjack) + counts on generated "crafting-chain" worlds; "The crafting-chain generator was written for this comparison" (`design.md:127`) |

### Solution test, heuristic, options, failures

| Part | Introduced | Justification |
|---|---|---|
| `UnbindableParameter` registration rule | ADR-0005 | General ("regression binds a parameter in exactly those two ways") + spike |
| Groundness check; skip unground solution and continue | ADR-0005 + 2026-09-15 amendment | Example; "Resolved with the user ('keep searching')" |
| `h` = count of open conditions unsatisfiable in `s0`; pluggable | Epic 04 | Stated inadmissible from the start; "near-optimal rather than provably optimal" |
| Two-phase cost (regress-time estimate, ground re-evaluation) | Epic 04 d.7 | Stated; audit notes the estimate "is never re-validated" (`A/2026-11-06-…/proposal.md:114-115`) |
| Options: `maxIterations`, `timeout`, `maxPlanLength`, heuristic, candidate ordering, cancellation | Epic 04 | ADR-0002 |
| Option `branchOverTiedConditions` (off by default; skips stages 2–3) | ADR-0008 d.5 | Measurement: `survival-agent` 164 → 6,653 nodes |
| Option `observer` | ADR-0014 | Tooling |
| Failure kinds `SearchExhausted`, `IterationLimitReached`, `TimeoutReached`, `Cancelled` | Epic 04 | ADR-0002 |
| Failure kind `UngroundPlanStep` | ADR-0005 | Example |
| Push order as cross-language contract (incl. "constraint check before plan-length check"; not-discharged branch last) | ADR-0009; extended by Audit | Needed because `nodesExpanded` is pinned; "writes down what all three ports already do" (`A/2026-11-06-…/design.md:110`) |

---

## 3. Admissions of incompleteness, and the workarounds given to hosts

### Admissions (exact wording)

- Epic 04 proposal: the clobber check "is conservative by design: it may reject some workable plans, but
  it never admits an unsound one — completeness refinements are explicitly deferred"
  (`A/2026-07-07-regressive-planner/proposal.md:36-38`).
- Epic 12: "The epic-boundary hunt showed that makes the planner incomplete" (`A/2026-09-15-…/design.md:161`).
- ADR-0005: "The bindable-parameter rule does not and cannot eliminate the `UngroundPlanStep` failure
  class" (`docs/adr/0005…:135-136`).
- ADR-0008 context: the two baseline properties "make the planner fail on problems it should solve" (`:14-15`).
- ADR-0008 d.3: "the canonical order decides and may decide wrongly" (`:118-119`).
- ADR-0008 consequences: "The selection rule is a heuristic, not a proof… it is not a completeness
  argument, and this record does not present it as one" (`:302-305`); "The default rule has a reachable
  limit" (`:306`).
- Epic 14 design: the branching option "does not make the search complete either" (`A/2026-09-21-…/design.md:51-52`).
- planner.md:482: "the search is still not complete. After Epic 16, a solvable problem still misses in
  exactly three ways. None of them is the clobber check."
- planner.md:484 (class 1): "the planner does not pick a constant for it… This was the largest class of
  missed plans measured in this epic's fuzz."
- planner.md:485 (class 2): "the default rule commits to one… the default rule cannot see it."
- planner.md:486 (class 3): "the plan that achieves the other condition last, which would have been
  sound, is never generated, and `branchOverTiedConditions` cannot help".
- planner.md:488: "Class 3 is not exotic; the two most common GOAP idioms hit it."
- planner.md:493: "`SearchExhausted` and a tripped iteration cap alike mean 'this search found no
  plan', never 'the goal is unreachable'."
- planner.md:362: `h` "is **not admissible**… Plans are therefore near-optimal rather than provably optimal."
- planner.md:371: "This is a discriminator, not a completeness guarantee, and not a superset of
  positional tie-breaking."
- planner.md:427-433: on an unsolvable domain with an unbounded regress chain "search cost grows
  superlinearly with depth… PlanT has no cycle detection".
- ADR-0009 consequences: "A newly documented, not newly created, completeness boundary remains" (`:723`).
- Audit proposal: "the documented completeness boundary is far wider in practice than the documents
  suggest" (`A/2026-11-06-…/proposal.md:36-37`); fetch-and-return "runs to the 20,000-node cap after
  45 s in TypeScript although a three-step plan exists" (`:42-43`); "The diagnostics are
  indistinguishable from an unsolvable goal" (`:46`).
- Rust API doc: `SearchExhausted` "is **not** proof that no plan exists"
  (`rust/crates/plant-planner/src/planner.rs:37-38`).
- In flight: "The planner can report `SearchExhausted` for an ordinary goal that has a plan"
  (`look-ahead-tie-break/proposal.md:10`); "About a third of the solvable crafting-chain worlds still
  fail" (`:86`); "Any single-choice rule has such worlds" (`design.md:143`).

### Measured miss rates the record itself reports

| Source | Worlds | Default options |
|---|---|---|
| Epic 16 fuzz, after the change (`docs/adr/0009…:478-483`) | 5,641 solvable random domains, plans ≤ 5 steps | 5,102 solved; 539 missed (81 exhausted, 453 unground, 5 iteration cap) |
| same, `branchOverTiedConditions` | same | 5,123 solved; 518 missed |
| Epic 14 close (`A/2026-09-24-…/proposal.md:255-256`) | 17,362 domains | default rule lost "3 in 17,362 domains (about 0.02%)" relative to the pre-epic planner |
| Audit (`docs/adr/0008…:249`) | ~54,000 domains | F1 "about 0.1% of solvable random domains" |
| In flight, general (`design.md:114`) | 1,730 solvable | 1,527 solved today |
| In flight, crafting chains (`design.md:113`) | 7,084 solvable | 4,475 solved today; 4,758 with the new rule |
| In flight, lumberjack (`proposal.md:21-22`) | 235 goals | 85 fail today; 50 after, "all 50 are impossible" (so 35 solvable goals fail today) |

Arithmetic note (mine, not the record's): Epic 16's design attributes the 539 default misses to 453
unground + 18 tied-selection + 56 selection commitment + 1 length bound + 5 iteration cap = 533
(`A/2026-09-24-…/design.md:113-118`). Six default misses (and one under branching: 518 vs 517) are not
assigned to any listed mechanism, in the same document that says the planner misses "in three ways".
The record does not explain the difference.

### Corpus scenarios that pin a known limitation (failure expected for a goal that has a plan)

| File | Expectation | The valid plan the description names |
|---|---|---|
| `corpus/Soundness/selection-commitment-boundary.json` | `searchExhausted`, 1 node, with branching on | `Mark(a), PrepA` |
| `corpus/Domains/fetch-and-return-selection-commitment.json` | `searchExhausted`, 59 nodes (`maxPlanLength: 3`, branching on) | `Walk(yard, shop), PickUp, Walk(shop, home)` |
| `corpus/Soundness/consume-and-restore-selection-commitment.json` | `searchExhausted`, 2 nodes | `Use, Return, Op2` |
| `corpus/Domains/reuse-beyond-selection-default.json` | `searchExhausted`, 10 nodes | cost-8 plan, found by its `-branching` twin in 62 nodes |
| `corpus/Failures/unground-plan-step.json` | `ungroundPlanStep` | Not stated in the description. `Explore(x)` for any constant would satisfy the existential goal; the design says the planner "does not pick a constant" |

Scenarios that pin a known *suboptimal* plan rather than a failure:
`corpus/Domains/woodcutter-three-condition-default.json` (cost 13; its `-branching` twin finds cost 7)
and `corpus/Domains/selection-loses-order-independent-plan.json` (cost 3; twin finds cost 2).

Scenarios whose `searchExhausted` is, per their descriptions, the correct answer (not limitations):
`clobber-conservative-prune`, `clobber-must-equal-still-prunes`, `clobber-no-unsound-plan`,
`nogood-violated-by-regress-binding`, `unsolvable-goal`, `length-cap-exhaustion`,
`nogood-chain-stays-bounded` (iteration cap on an unsolvable domain). Note
`clobber-conservative-prune.json` keeps a name that its own description disowns ("PINS CONSTRAINT
ENFORCEMENT, NOT CONSERVATISM").

If the in-flight change lands, `reuse-beyond-selection-default` flips to a plan and a new pair
`look-ahead-limit-default` / `-branching` pins a world "that plans today and will not after this change".

### Workarounds hosts are told to use

1. "Plan the sub-goals in sequence and replan from the resulting state" (planner.md:495; concepts.md:207).
2. "Drop a delete the model does not need" (planner.md:496).
3. "Add a second achiever of the condition that is being forced last" (planner.md:497).
4. Set `branchOverTiedConditions`: "Prefer trying it per call on a goal that exhausted, not as a
   default" (concepts.md:176-177); it "only helps tied-selection misses" (concepts.md:204).
5. For unground solutions: "pass a ground goal, or… give the schema a precondition that binds the
   parameter against a state fact" (concepts.md:154-155).
6. "A host modeling a domain where operators can regress without bound should set a `timeout` or
   `maxPlanLength`" (planner.md:435-436; ADR-0009:576-579).
7. Substitute a host heuristic (planner.md:362) or candidate ordering (planner.md:374).
8. Cost functions should "return a lower-bound estimate when parameters are unbound"
   (`A/2026-07-07-…/design.md:218-219`).
9. Read every `SearchExhausted` / `IterationLimitReached` as "found no plan" (planner.md:493).

---

## 4. "Only adds / never removes / purely efficiency / changes no result" claims

| # | Claim | Location | Status |
|---|---|---|---|
| 1 | "Today's search tree is therefore a subset of the new one: the discharge rule can only add reachable plans, never remove one." | `docs/adr/0008…:92-93` (2026-09-17) | **Withdrawn** 2026-11-04: "are wrong under ADR-0005's groundness rule" (`:233-235`). The rule shipped in all ports for about six weeks |
| 2 | Free discharge "is free and strictly dominating… every plan reachable without the discharge is reachable with it at no greater cost" | `docs/adr/0008…:75-78`; `A/2026-09-21-…/design.md:243-245` | **Withdrawn**, same amendment |
| 3 | "No new completeness loss from the discharge rule. Discharging must never *remove* a plan the planner finds today" | `A/2026-09-21-…/design.md:19-20` (goal) | **Not met as shipped** (F1); met after 2026-11-06 per the record |
| 4 | Restated: "the discharge rule can only add reachable plans, never remove one… An earlier version of this rule dropped that branch whenever a free match existed, which made this sentence false… it is true again" | `docs/designs/planner.md:212` | Stands. Scoped to the discharge rule; says nothing about the selection change made in the same epic |
| 5 | "a more-bound substitution produces fewer false unifications, so the check prunes strictly less without becoming any less sound" | `docs/adr/0008…:98-99` | Not withdrawn; the conservative check it describes no longer exists |
| 6 | "Soundness is not weakened." | `docs/adr/0008…:140`; `docs/adr/0009…:496`; Epic 14 and 16 proposals | Stands; every fuzz run in the record reports 0 unsound plans |
| 7 | Duplicate-effect collapse "is purely an efficiency property — it changes how many redundant children a node produces, never which plans are reachable" | `docs/designs/planner.md:204` | Stands. Same sentence admits "no corpus observable can detect it" |
| 8 | Duplicate nogood dropping "changes no branch's eventual outcome: no result and no `nodesExpanded` changes" | `docs/adr/0009…:522`; planner.md:263 | Stands |
| 9 | "No constraint, no change… expands the same nodes in the same order as before this epic" | planner.md:281; ADR-0009 d.13 | Stands for node counts. For wall-clock it was first false ("Both no-constraint workloads regressed", `docs/adr/0009…:275`), then fixed |
| 10 | Rust representation fixes: "Behavior is unchanged" / "a representation change, not a behavior change" | `docs/adr/0009…:297, 346` | Stands |
| 11 | Complete check "never returns a costlier plan than the conservative check where both solve a domain"; "Solved before but not now: 0" | `docs/adr/0009…:144-146, 485` | Empirical only (one 20,000-seed run). Decision 12 credits "decision 9's admissibility argument" (`:211`) for this, but decision 9 says "`h` was already inadmissible" (`:141`). The record contradicts itself here |
| 12 | "keeping the kept branch recovers the plans and loses none" | `docs/adr/0008…:250` | Empirical (fuzz); stands |
| 13 | A returned plan "can change only if an extra branch is popped *and* reaches a solution first, which requires it to be cheaper" | `A/2026-11-06-…/design.md:118-120` | Stands; not re-examined in the record |
| 14 | Unification engine "gain[s] no new type, no new dependency" | `docs/adr/0009…:121-122` | **Superseded** by the PR-review amendment (`:604-605`) |
| 15 | "all observable behavior is unchanged — these are performance changes only" (Epic 12 hot paths) | `A/2026-09-15-…/proposal.md:76` | Stands (outside the search) |
| 16 | "Observing never changes the outcome, the node counts, or the order of the search." | planner.md:471 | Stands |
| 17 | In flight: retry-on-exhaustion "would lose no plans" / "would lose nothing" | `look-ahead-tie-break/proposal.md:88`, `design.md:171` | Not adopted; the chosen rule knowingly loses 17 of 4,475 |
| 18 | In flight: "No new ADR: the search, its moves and the clobber check are unchanged." | `look-ahead-tie-break/proposal.md:5-6` | Same proposal says returned plans change and some goals "will stop planning" |

Related claims of the form "X is the only/complete remaining cause", all later contradicted:
- "The complete alternative — carrying disequality constraints" (baseline planner.md) → after it shipped,
  "the search is still not complete".
- "Closes the first of two completeness gaps" (`A/2026-09-21-…/proposal.md:11`) and "the second of the
  two" (`A/2026-09-24-…/proposal.md:11`) → the same Epic 16 names three remaining classes; the Audit
  then found F1 and F2.
- "misses in exactly three ways" (planner.md:482, written 2026-09-24) → six weeks later the Audit found
  two further mechanisms (F1, F2). Both were fixed, and the sentence was kept. The user rejected
  documenting F1 "as a fourth completeness class… fix both" (`A/2026-11-06-…/design.md:77`).
- Audit: F1 "is the only class of plan the planner used to find and no longer does"
  (`A/2026-11-06-…/proposal.md:25`). Epic 14's own record lists plans lost to the selection swap
  (3 of 6 orderings → 0 of 6; "3 in 17,362"). The Audit sentence does not mention them.
- Epic 04: exhaustion is "provably no plan under these schemas; the host should not retry with a bigger
  budget" (`A/2026-07-07-…/design.md:258-259`) → "never 'the goal is unreachable'" (planner.md:493).
  planner.md:425 still says "Unsolvable goals are discovered by search exhaustion".

---

## 5. Signs for and against "patched piecemeal"

### For

**Every search rule added after the baseline cites a specific failing example.** Counted from
section 2, 17 landed and 2 in flight:
1. `UnbindableParameter` rule (`Clean`)
2. groundness check and `UngroundPlanStep` (`Explore`)
3. skip-unground-and-continue (`Explore` / `VisitKnown`)
4. discharge walk (woodcutter)
5. binding-discharge fork (`Make(?y)`)
6. independent free and binding forks (`Act(?y)`)
7. duplicate-effect collapse (two add effects, same θ″)
8. add-wins exemption and probe under θ″ (`Refresh(?x)`)
9. consumer-first (woodcutter, reversed goal)
10. destroyers-first (`MakeZed` / `MakeAlpha`)
11. canonical order (reversed goal)
12. `branchOverTiedConditions` (case K, reuse two regressions deep)
13. three-way probe and fact-pair nogood (`mature(tree7)`; `Cut` / `link`)
14. checking rule (same epic; re-aimed `clobber-conservative-prune`)
15. nogood dedup (`S0` / `S2` chain)
16. every discharge forks (`Mk` / `Sx`)
17. protected conditions join the walk (`Refresh`, `Refresh2`)
18. in flight: used-up exception (lumberjack)
19. in flight: whole-chain stage (lumberjack)

I found none introduced from a general design argument alone.

**Justified only by a counterexample and/or counts on generated worlds: 9 of the 19** (items 3, 4, 5,
6, 9, 10, 12, 18, 19). One more (7, the duplicate collapse) is asserted as efficiency-only without
either kind of support. The baseline's fewest-candidates-first stage also rests on an analogy only.

**Rules withdrawn or replaced after they were written.**
- Shipped, then withdrawn or replaced: 2. ADR-0008's free-match no-fork (shipped 2026-09-21, withdrawn
  2026-11-06) and ADR-0009's probe set (shipped 2026-09-24, replaced 2026-11-06).
- Amended before merge: 1. ADR-0005's return-on-first-unground.
- Replacement pending: 1. ADR-0008's consumer-first (the in-flight change says it "has two faults").
- Defects fixed inside the epic that introduced them. Epic 14: "The last four pin defects this epic
  actually shipped and had to fix"; I can identify three distinct behavioural defects behind those pins
  (items 6, 7, 10), plus the eager relation tables ("roughly 3×" slower, `docs/adr/0008…:170`). Epic 16:
  nogood lists quadratic in depth, found "in branch review", plus the `SearchNode` size regression.

**Each fix exposed the next problem; the record says so in these words.**
- "It predates this epic, which only makes it visible by removing the conservatism that hid it"
  (`A/2026-09-24-…/design.md:337-338`).
- "the two defects are regressions or gaps introduced by the last two algorithm changes"
  (`A/2026-11-06-…/proposal.md:57`).
- Stage 3 (destroyers-first), added to fix a loss, is what the in-flight design blames for the
  lumberjack failure: "Stage 3 then prefers `hasAxe`" (`look-ahead-tie-break/design.md:25`). The
  in-flight rule in turn loses a world that "Today, destroyers first… finds" (`design.md:139`).

**Wrong causal attributions: 3 recorded.** ADR-0008 d.3 ("half right"); `selection-loses-order-independent-plan`
("That was wrong"); the ~9% Rust residual first "real", then "measurement contamination".

**Rule order or shape chosen by measurement: 2 explicit.** The in-flight stage order (D3, five-row
table); `branchOverTiedConditions` default. For the order consumer-first → destroyers-first in ADR-0008,
no reason is recorded.

**Deferral statements: at least 16.**
1. "completeness refinements are explicitly deferred" (Epic 04 proposal).
2. Disequality constraints "deliberately out of scope for v1" (baseline planner.md).
3. Closed set: "Revisit only with… profiling evidence" (Epic 04 design).
4. "Conservative-prune losses are knowingly left in place" (ADR-0008 d.8).
5. "Epic 16 owns it" (ADR-0008 d.3).
6. Epic 14 non-goal: "A completeness guarantee for condition selection."
7. Perf residual "has not been profiled" (ADR-0008:179).
8. Node-count gate "Recorded here as future scope, not done" (ADR-0008:205).
9. Selection commitment "deliberately left to a future epic" (ADR-0009:731).
10. "**Recorded as boundary, not scope.**… a future epic can take it up" (`A/2026-09-24-…/design.md:342-343`; planner.md:499).
11. Cycle detection "deferred by decision, not fixed here" (ADR-0009:576).
12. Epic 16 non-goal: "Choosing a constant for an unbound parameter" — the largest measured miss class.
13. "Closing this gap is future scope" for three behaviours planner.md does not specify (planner.md:171-172).
14. Lifting selection commitment "is a separate design question with its own ADR" (`A/2026-11-06-…/proposal.md:169-170`); a diagnostic for it "Worth a follow-up".
15. "Whether an identical duplicate condition needs its own kept branch was not investigated" (`A/2026-11-06-…/design.md:250-251`).
16. In flight: "Finding every plan" out of scope; retry-on-exhaustion "is the next thing to consider".

**The authoritative design is not self-contained.** planner.md:146-173 lists three behaviours it does
not specify; its pseudocode returns a plan at an empty open set with no groundness check (line 312).
The spec still requires that standardize-apart "rename the variables in a constraint" and that nodes
differing only in constraints be "treated as distinct" (`spec.md:230-235`), while ADR-0009 says "There
is no renaming step for a nogood" (d.6) and "Node identity is untouched, because none is tracked" (d.8).

**Growth.** See section 7: the algorithm section of planner.md grew from 733 to 5,214 words; the
non-test part of `planner.rs` from 754 to 1,821 lines; 18 of the spec's 26 requirements post-date Epic 04.

### Against

**Rules with a stated invariant or general argument: 9 of the 19** (items 1, 2, 8, 11, 13, 14, 15, 16, 17).
1. The bindable set is exactly preconditions ∪ adds (ADR-0005 d.1).
2. An unground solution is an expected outcome under ADR-0002's unchanged bug-versus-failure rule
   (ADR-0005 d.2).
3. Add-wins exemption follows from `(state − deletes) ∪ adds` (ADR-0008 d.2).
4. Canonical order is structural, so selection is deterministic across ports (ADR-0008 d.4).
5. A nogood as a fact pair is the negated MGU (ADR-0009 d.2).
6. Nogood checking is exact under a monotone substitution, and a groundable solution carries no pending
   nogood (ADR-0009 d.5), asserted in debug builds.
7. Duplicate nogoods are outcome-equivalent under every extension of θ (2026-09-23 amendment).
8. The always-present kept branch makes the pre-step-reuse tree a subset (planner.md:212). This
   replaced an argument that was wrong.
9. Discharging a protected condition loses no guarantee ("Why it is sound", ADR-0009:644-654).

Eight of the nine concern soundness, failure classification, the constraint machinery, or the
discharge walk. The ninth, canonical order, is argued for determinism only. I found no argument anywhere in the record that a
selection rule preserves the set of reachable plans; the record says the opposite ("a heuristic, not a
proof").

**Soundness has not moved.** I found no record of any shipped version returning an unsound plan. Every
fuzz table in the record reports 0 unsound (ADR-0009:483; `A/2026-11-06-…/design.md:301-305`;
`look-ahead-tie-break/design.md:116`). All churn is in completeness, plan cost, and performance.

**Process.** Every change has a proposal, design, and ADR or dated amendment. Wrong claims are
retracted in place with the original text kept. Ground truth is brute-force forward search. Each new
corpus pin states an ablation. Since Epic 16, node counts are pinned under eleven orderings. Rejected
alternatives are recorded with their numbers.

**Candour.** The limits are stated plainly and pinned as data (section 3), including the statement that
class 3 hits "the two most common GOAP idioms".

### Count summary

| Indicator | Count |
|---|---|
| Post-baseline search rules, landed / in flight | 17 / 2 |
| …that cite a named failing example | 19 of 19 |
| …justified only by example or generated-world counts | 9 |
| …with a general argument or invariant | 9 (none about which condition to select) |
| …asserted without either | 1 |
| Shipped rules later withdrawn or replaced | 2 (plus 1 amended before merge, 1 replacement pending) |
| Defects fixed inside the epic that introduced them | 4 behavioural (3 in Epic 14, 1 in Epic 16) and 2 performance |
| Recorded wrong attributions | 3 |
| Deferral statements | ≥ 16 |
| Dated amendments to ADR-0005 / 0008 / 0009 | 1 / 4 / 3 (ADR-0009 also carries an inline 2026-12-22 note from ADR-0014) |
| Recorded unsound plans from a shipped version | 0 |

---

## 6. Is the root cause stated in general terms?

**Yes, but only in fragments, and the clearest statement is in the uncommitted change.**

The most general statement in the record
(`openspec/changes/look-ahead-tie-break/design.md:7-9`, uncommitted):

> "Selecting a condition makes its achiever the *last* step of the plan still to be built. Every later
> move places a step before it. Selection therefore decides order, and the default search never
> revisits it."

and `design.md:143`: "Any single-choice rule has such worlds."

Earlier, committed statements of the same mechanism, each attached to one example or one class:
- ADR-0008 context (`:28-29`): "**Which condition is selected decides whether reuse can fire at all.**
  The first-regressed condition's achiever becomes the *last* step of the plan."
- Epic 14 proposal (`:45-46`): "condition selection (fewest candidates first, with no branching over
  which condition is chosen) makes this worse."
- planner.md:486: "Selecting a condition makes its achiever the *last* step of the partial plan."
- planner.md:493: "The mechanism is the same in both: the condition with the fewest candidates has its
  achiever fixed as the *last* step, and the other condition cannot be re-established after it."
- concepts.md:182-186, same wording.
- Audit design D7 names the architecture in passing: "lifted regression over goal sets, total order,
  nogood clobber check" (`A/2026-11-06-…/design.md:147-148`).

What the committed record does **not** do:
- It does not say that classes 2 and 3 are one cause. They are presented as separate classes, told apart
  by whether candidate counts tie (planner.md:485-486). Only the in-flight design treats selection as a
  single ordering commitment.
- It does not connect class 1 (unground solutions, the largest measured class at 453 of 539 misses) to
  any general cause. It is described as "the planner does not pick a constant".
- A comparison with textbook goal-set regression or with partial-order planning: **not found** in any
  ADR, design, or change. `docs/reference/strips.md:133-135` discusses goal interleaving and concludes
  "the goal-at-a-time *search* is what you should not copy", but no PlanT document cites it.
- A statement of what would make the search complete, other than "branching over *every* open condition,
  or a selection rule that looks at deletes as well as candidate counts" (planner.md:499): **not found**.

### Branching over every open condition: who rejected it, on what evidence

| Where | Wording | Evidence |
|---|---|---|
| Epic 14 design, Alternatives (`A/2026-09-21-…/design.md:579-581`); ADR-0008 alt. 5 (`:63-64`) | "rejected outright" | "a one-condition goal went from 6 to 66 nodes, a variable goal from 3 to 295, and two existing corpus scenarios (`blocks-world-sussman`, `survival-agent`) failed" |
| Epic 16 design (`A/2026-09-24-…/design.md:340-343`); planner.md:499 | "Recorded as boundary, not scope" | No new measurement. Reasoned from "the cost profile `branchOverTiedConditions` already showed (about 40× nodes on `survival-agent`)" |
| Audit proposal (`A/2026-11-06-…/proposal.md:167-171`) | "ADR-0008 measured branching over every open condition at a 10× to 100× node increase and rejected it" | Restates the Epic 14 figures (66/6 = 11×, 295/3 = 98×). Names an untried alternative: "fork on the clobbered condition when a kept-open condition is what prunes a branch" |
| In flight (`look-ahead-tie-break/design.md:176-177`) | "ADR-0008 rejected it on cost" | One new data point: "On the lumberjack goal it found no plan within 200,000 nodes." |

Gaps in that evidence, from the record:
- The only measurement of full branching on small cases is the Epic 14 prototype, "reverted after
  measuring", on the pre-nogood, pre-fork-everything planner. It was not repeated after ADR-0009 or the
  Audit.
- How the two corpus scenarios "failed" (iteration cap, wrong plan, or other): **not found**.
- Who made the decision: the design author; ADR-0008 was accepted with it. A user ruling on this
  alternative specifically: **not found** (user rulings are recorded for other questions, e.g.
  `A/2026-09-24-…/design.md:685-687`).
- Whether full branching was tried together with duplicate detection, a closed set, or any
  symmetry-breaking: **not found**. ADR-0009 d.8 records that no closed set exists.
- For comparison, the cost of the tied-only option: `survival-agent` 164 → 6,653 (40×),
  `blocks-world-sussman` 11 → 395 at the time, 17 → 730 now (planner.md:438). On 714 crafting-chain
  worlds: default 459 solved in 21,236 nodes; in-flight rule 486 in 25,171; branching 499 in 666,645
  (`look-ahead-tie-break/design.md:120-121`).

---

## 7. Size facts

| Item | Size |
|---|---|
| `docs/adr/0001-…` | 49 lines |
| `docs/adr/0005-…` | 138 lines |
| `docs/adr/0008-step-reuse-in-regression.md` | 319 lines, 3,640 words |
| `docs/adr/0009-complete-clobber-check-through-nogoods.md` | 731 lines, 8,536 words (lines 243–494, about 250 lines, are decision 13's benchmark history and decision 14's fuzz record) |
| `docs/designs/planner.md`, whole file | 520 lines, 8,917 words |
| …"The Planning Algorithm" up to "Performance Controls" (lines 142–411) | 270 lines, 5,214 words |
| …"The Planning Algorithm" through "Completeness Boundary" (lines 142–500) | 359 lines, 7,146 words |
| `openspec/specs/regressive-planning/spec.md` | 300 lines; **26 requirements, 54 scenarios**; 18 of the 26 post-date Epic 04 |
| `rust/crates/plant-planner/src/planner.rs` | 4,344 lines; `mod tests` at line 1822 |
| …above `mod tests` | 1,821 lines: 141 blank, **558 comment-only** (126 doc, 432 `//`), **1,122 code** (incl. 29 attribute lines) → comment : code = **0.50** (1 : 2.0) |
| Corpus | 53 scenario files; 5 pin a limitation, 2 pin a known-suboptimal plan |

Growth over time (from `git show <commit>:<path>`):

| Commit | Date | planner.md algorithm section (lines / words) | planner.rs above tests (lines) | comment : code |
|---|---|---|---|---|
| `8288b00` | 2026-08-03 | — | 754 | 0.24 |
| `af1f22c` (Epic 12) | 2026-09-15 | 99 / 733 (state before Epic 14) | 901 | 0.32 |
| `4546b8f` (Epic 14) | 2026-09-21 | 199 / 3,093 | 1,366 | 0.44 |
| `96cf40c` (Epic 16) | 2026-09-24 | 266 / 4,368 | 1,661 | 0.55 |
| `89392e5` (Audit) | 2026-11-06 | 270 / 5,167 | 1,673 | 0.54 |
| `cb1ae2a` (observer) | 2026-12-22 | 270 / 5,214 | 1,821 | 0.50 |

Whole-file planner.md: 232 lines (2026-07-06) → 248 → 355 → 438 → 453 → 520. The algorithm section is
seven times its pre-Epic-14 word count. Three calendar weeks (2026-09-15 to 2026-09-24) account for
most of the growth in both the design and the code.

---

## Not read

The handoff document for the `look-ahead-tie-break` investigation (kept outside the repository), the .NET and TypeScript planner sources,
`tasks.md` files, ADR-0002/0006/0014 bodies (ADR-0014 only through its marks in ADR-0009 and
planner.md), and the guide beyond `concepts.md:136-215`. Nothing above depends on them.
