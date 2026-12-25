# PlanT planner audit: is the algorithm a patched mess?

Written 2026-12-25. Repository `main` at `09ee858`, untouched by the investigation.
Everything here was run in scratch copies outside the repository. Paths below are relative to this folder; [README.md](README.md) maps each one and says how to rebuild the scratch copies.
Only the Rust port was run for the experiments. The .NET and TypeScript ports were run only for the
reproducibility check.

## Verdict

The suspicion is right about one part of the planner and wrong about another, and the audit found a
larger problem that the tie-break work never touched.

1. **Soundness is in good shape.** An independent attack (own generator, own plan checker) replayed
   173,736 returned plans over 119,985 worlds and rejected none. The checker caught seven of eight
   deliberately injected faults, and the eighth was harmless. Goal order never changed a result in 95,600
   permuted runs. All six written soundness arguments hold; one is worded incompletely (a documentation
   fix, `soundness.md` section 5).
2. **Condition selection is patched, and the look-ahead proposal is another patch.** Every selection rule
   was added for a specific failing example and tuned by measurement. None has a general argument. The
   cause is single and simple: selecting a condition fixes the order of the plan, and the search never
   goes back on it.
3. **On ordinary worlds the planner is weaker than any document says.** On six small worlds written for
   this audit, it finds a plan for 311 of 623 solvable goals. On the two movement-and-carry worlds it
   finds 16 of 174. The proposal changes neither of those two numbers materially.
4. **Two defects are independent of all that**: the returned plan can differ from run to run, and the
   iteration limit bounds neither memory nor time.

## 1. How the algorithm got here

Full paper trail: `history.md`.

- 19 search rules were added after the first version (17 landed, 2 in the uncommitted proposal). All 19
  cite a named failing example. 9 carry a general argument or invariant, and all 9 are about soundness,
  constraints, failure kinds or the discharge walk. The selection rules have none.
- Claims were withdrawn after shipping. ADR-0008's "the discharge rule can only add reachable plans, never
  remove one" shipped 2026-09-21 and was withdrawn 2026-11-04.
- The count of known gaps was wrong each time: "first of two completeness gaps", then "exactly three
  ways" (still in `planner.md`), then the November audit found two more.
- Fixes exposed the next problem. Destroyers-first was added to fix a loss, and the proposal blames it for
  the lumberjack failure. The proposal's own rule was the best of about 22 orderings of the same stages
  tried in the scratch copy (`match rule` in the handoff's `planner.rs`).
- The root cause is written down only in the uncommitted proposal: "Selection therefore decides order, and
  the default search never revisits it." The committed design treats it as two unrelated classes.
- The repository's own reference warns against it. `docs/reference/strips.md`: "the goal-at-a-time search
  is what you should not copy."
- Branching over every open condition was rejected once, in September, on a prototype that was reverted,
  before the constraint rules existed, with no duplicate elimination. It was never measured again.

## 2. The root cause, tested

The planner works backward. It picks one unmet condition, and whatever supplies it becomes the last step
of the part of the plan still to be built. It then never considers supplying a different condition last.
That choice is safe in constraint solving, where order does not matter. Here the choice is the order.

The test: a scratch variant that keeps today's choice as the first thing tried and also allows a regress
through any other open condition (duplicates removed, see section 7). Two schedules were tried: a small
priority penalty per departure from today's choice ("penalty"), and running today's search first and
widening only if it fails ("widen").

Generated worlds, fresh seeds from 2,000,001, brute-force oracle (`results/run1.txt`, `results/run2_bound.txt`):

| Worlds | Solvable | Today | Proposal | Tied branching | Revisit selection |
|---|---|---|---|---|---|
| Crafting chains, all | 4,221 | 2,689 | 2,838 (+165, −16) | 2,893 (+213, −9) | 3,257 (+568, −0) |
| Crafting chains, every parameter bound by a precondition | 1,633 | 1,379 | 1,470 (+95, −4) | 1,484 (+109, −4) | 1,633 (+254, −0) |
| General, every parameter bound by a precondition | 871 | 856 | 856 | 855 | 871 |

- "Search exhausted on a solvable goal" went from 723 to 0 on the first row. What remains there is a
  different class (section 5) and the node limit.
- No variant returned an invalid plan.
- With the widen schedule, goals that plan today keep the same node counts (16,869 → 16,869 on the 1,379
  commonly solved worlds), because the first pass is today's search.
- The corpus's pinned limits all become plans: fetch-and-return (no plan after 20 s and 12,485 nodes → cost 3 in 26 nodes),
  consume-and-restore, selection-commitment-boundary, reuse-beyond-selection (`results/pins.txt`,
  `results/corpus_run.txt`). The proposal's known loss is not lost.
- Naive branching over every condition, which ADR-0008 rejected, is as bad as recorded: it hits the limit
  on `blocks-world-sussman`. The ordered, de-duplicated variant solves it in 17 nodes, as today.

## 3. Ordinary worlds

Six worlds written for this audit, in `worlds/`. For each, every goal of one to three conditions from a
pool of about ten was checked against an exhaustive forward search of the whole reachable state space.
Node limit 20,000; per-call timeout 5 s (2 s for courier and keys).

| World | Solvable goals | Today | Proposal | Revisit selection (penalty) |
|---|---|---|---|---|
| Lumberjack (the visualizer's world) | 174 | 142 | 174 | 174 |
| Blocks, three blocks | 73 | 67 | 67 | 73 |
| Kitchen | 92 | 36 | 36 | 90 |
| Forge | 110 | 50 | 48 | 110 |
| Courier (robot carries things between rooms) | 80 | 8 | 8 | 16 (22 with widening) |
| Keys and doors | 94 | 8 | 8 | 28 (36 with widening) |
| **Total** | **623** | **311** | **341** | **491** |

- The proposal's whole gain is in the lumberjack world it was designed against. It gains nothing in the
  other five and loses two goals in the forge.
- `branchOverTiedConditions` on the first four worlds: 345 of 449.
- Single-condition goals fail today. "Put the parcel in the lab" is four steps and runs to the node limit.
- The courier and keys results are the largest finding. Revisiting selection does not fix them.

## 4. The second structural problem: movement and carrying

Not fully diagnosed. What was measured:

- Backward search builds sets of conditions that no real state satisfies, such as "robot in the hall" and
  "robot in the lab" together. It cannot tell, so it keeps extending them.
- Declaring those facts as exclusive and pruning such nodes (a scratch hack) helped only a little: courier
  went from 8 to 20 of 80 (`results/worlds_courier_inv.txt`).
- A plain forward search from the start state solved all 80 courier goals and proved the other 92
  impossible, in 0.14 s in total. It was the oracle for every hand-written world.
- That same forward search fails on the corpus's `survival-agent` (300 facts): no plan within 3,000 states
  and 8.9 s, where today's planner needs 164 nodes and 3 ms. So ADR-0001's reason for searching backward
  holds for large fact stores, and forward search is not a drop-in replacement.

Which of these is the right fix is an open design question. It needs exploration before any proposal.

## 5. The free-parameter class

On generated worlds, the largest class of failures is not selection. It is a step left with a parameter
nothing binds (ADR-0005, `UngroundPlanStep`): 804 of 4,221 crafting worlds.

- It comes from operators whose parameter appears only in the add list, planned for a goal with a variable.
  Example: `S5(?x)` needs `p4`, adds `p5(?x)`; goal `p5(?x)`. Any value works and the planner will not pick.
- No named domain in the corpus has such an operator. It appears only in fuzz-derived and validation cases.
- The handoff's "about a third of solvable crafting worlds still fail" is mostly this class. Without it,
  today fails 254 of 1,633 (16%), and all 254 are selection.

This is a modelling outcome with its own failure kind. A language-server lint is a better home for it than
more search machinery.

## 6. Two independent defects

**The returned plan is not reproducible** (`determinism.md`).
- Cause: with no candidate ordering, matching facts are tried in hash-set order
  (`rust/crates/plant-fact-store/src/state.rs:334`, `dotnet/src/PlanT/States/State.cs:237`).
- Effect: 52% of solved crafting worlds returned different steps across runs. Cost never differed. Under an
  iteration limit, success itself flips (18 successes, 12 failures in 30 processes on a six-fact world).
- TypeScript is reproducible but follows the order facts were written in, so the three ports can disagree.
- Four specs promise the same result for the same inputs. The gap was recorded in September as "follow-up
  scope" and never taken up.
- The corpus does not flake because no scenario with a multi-fact match asserts steps.

**The iteration limit bounds neither memory nor time** (`soundness.md`, `harness/soundness/findings/`).
- The limit counts nodes taken off the queue. One expansion can push thousands.
- A world with 2 operators and 4 facts, `branchOverTiedConditions` on and the default limit, is killed at a
  2 GiB cap. At 300 iterations it has pushed 125,894 nodes.
- It also happens under default options: another generated world exceeds the cap at 1,500 iterations.
- `timeout` is the only bound that works, and it is checked between expansions: a 1 s timeout was overrun
  to about 2 s, and one 1,500-iteration call ran for over 7 minutes with no timeout set.
- This, and my own parallel runs, are what exhausted the machine during the audit.

**The answer depends on names** (`soundness.md` section 7). The last tie-break stage compares names, so
consistently renaming predicates or constants changed success or failure in 29 and 9 of 4,000 worlds. In
the smallest case, renaming constants `d` and `e` to `w` and `v` turns a cost-4 plan into "search
exhausted" after 2 nodes. The counts include some cases decided by the iteration limit. This is the
selection problem again, seen from the host's side.

## 7. What a fix inside the current design would look like

This is a direction with measurements, not a design.

**Rule.** At each node the preferred condition (today's rule) gets resolve and regress as today. Every
other open condition also gets a regress, as a lower-priority alternative. A branch is skipped when it
discharges the preferred condition or an earlier alternative, because that selection already produces it.

**Why it is complete, in outline** (not independently checked). Take any node and any real plan that
finishes it. If that plan is empty, every open condition holds at the start, so resolving the preferred one
makes progress. Otherwise look at the plan's last step. If it supplies no open condition, drop it. If it
supplies some, regressing through it for one of those conditions is among the children, with the others
discharged or kept as the plan requires. Induction on plan length. This holds at the ground level; the
free-parameter class and the bounds remain.

**Costs measured.**
- Memory: a call that runs to the node limit peaked near 1.2 GB against about 100 MB today, because every
  node is a full copy. This needs engineering before anything ships.
- Impossible goals fail more slowly. In the lumberjack world the 50 impossible goals took 193 nodes in
  total today and about 37,000 with the variant.
- Schedule matters. Penalty costs nodes on goals that plan today (lumberjack: 19 times). Widening costs
  nothing there but wastes its first slice when today's search does not end.
- No timing benchmarks were run.

## 8. Recommended plan

1. **Shelve `look-ahead-tie-break`.** It is a guess about order that cannot be right for every world.
2. **Fix reproducibility.** Small, independent, and the specs already require it. The determinism report
   recommends ordering resolve candidates by the host's comparator, then the canonical condition order.
3. **Add a bound on nodes created**, so a call cannot exhaust memory under default options.
4. **Put the yardstick in the repository before changing the search again**: hand-written worlds, every
   small goal, an exhaustive oracle, a solve rate per world. Judge every later change on it.
5. **One ADR and one change: selection is a preference that the search can revisit.** State the
   completeness claim and have it proved, not sampled. Keep today's search as the first pass so pinned
   results do not move. `branchOverTiedConditions` becomes redundant. Tie-break stages become ordering
   only, and no more are added.
6. **Explore the movement problem separately** before proposing anything: exclusive facts, a better
   backward heuristic, or a forward engine for small stores.
7. **Correct the documents.** "Exactly three ways" is false. The guide should say plainly that
   fetch-and-carry goals commonly fail today.

Steps 2 and 3 are bug fixes and can go first. Step 4 comes before 5 and 6.

## 9. Corrections to the handoff and the proposal

- "About a third of solvable crafting worlds still fail": mostly the free-parameter class, not tie-breaks.
- "Branch over every open condition ... found no plan within 200,000 nodes": true of the naive form only.
- The node-count finding understates the defect: plans change, not only counts.
- The proposal's lumberjack claim holds: it solves all 174 solvable goals in my pool, and exhaustive search
  confirms the other 50 are impossible.
- The proposal's loss rate holds on fresh seeds (16 lost of 2,689; it reported 17 of 4,475).
- "The worlds were invented for this comparison" was the right worry: the gain does not transfer.

## 10. What was not done

- No run with default options (no plan-length limit) on generated worlds. It was killed and not repeated.
- No timing benchmarks.
- The variants are scratch hacks controlled by thread-locals, not candidate implementations.
- The completeness outline has not been checked by the logician.
- The .NET and TypeScript ports were not run with any variant.
- No soundness run isolated the protected-condition discharge case (argument b); its directed world
  returns its plan through a sibling branch.
- The soundness attack ran with iteration limits of 1,000 to 1,500, not the default 20,000, because of the
  memory cap. It skipped 15 seeds that exceeded the cap and did not ablate the duplicate-constraint rule.
  It covers the Rust port only.

## Corrections made after the report

Found on 2026-12-25 while the follow-up changes were drafted against the code and the raw results.

- **Section 5.** A variable in the goal is not required for the free-parameter class. An operator used for
  another of its effects also leaves the parameter unbound (ADR-0008's `Sx` example).
- **Sections 3 and 4.** "Put the parcel in the lab" fails today, but it is not an example of the movement
  problem alone: the revisit-selection variants found its plan (`results/worlds_c.txt`). `in(badge, depot)`,
  which no variant solved, is the cleaner example.
- **Section 6.** The second memory world (seed 52638) ran with the default selection options, an iteration
  limit of 1,500 and a plan-length limit of 8. "Under default options" overstated it.
- **Section 6.** A limit on nodes created bounds memory, not time. The call that ran for over 7 minutes
  held steady memory, so only a timeout stops it.
- Both memory worlds were measured under Rust's hash order and have not been rerun under a fixed order.

## Follow-up changes

Six OpenSpec changes were drafted from section 8, under `openspec/changes/`: `deterministic-candidate-order`,
`created-node-limit`, `completeness-boundary-corrections`, `solve-rate-yardstick`,
`revisit-condition-selection`, and `modelling-guide-by-world-type`, to be applied in that order. The movement
problem (step 6) has no change; it needs exploration first.

Step 1 is done: the `look-ahead-tie-break` draft was deleted on 2026-12-25. It was never committed, so the
references to `openspec/changes/look-ahead-tie-break/` in this report and in `history.md` cannot be followed in
the repository or its history.

## Files

- `examples/`: four `.plant` files with goals, checked against the unmodified planner.
- `worlds/`: the six worlds and their goal pools.
- `history.md`, `determinism.md`, `soundness.md`: the three delegated reports.
- `results/run1.txt`, `run2_bound.txt`, `worlds_a.txt`, `worlds_b.txt`, `worlds_c.txt`, `worlds_courier_inv.txt`,
  `pins.txt`, `corpus_run.txt`: raw results.
- `harness/core/`: the scratch planner as a patch against `rust/` at `09ee858` (`planner.patch`), with the
  harness tests `rust/crates/plant-planner/tests/audit.rs` and `rust/crates/plant-language/tests/worlds.rs`.
  [README.md](README.md) says how to rebuild it. Build with `CARGO_TARGET_DIR=/tmp/plant-audit-core-target`,
  `--offline`, through `harness/capped <limit>`.
