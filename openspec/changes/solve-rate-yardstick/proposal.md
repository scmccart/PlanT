# Proposal

**Status:** Approved on 2026-12-26.

## Why

Nothing in the repository measures how many reachable goals the planner finds. The scenario corpus pins single cases, so it can say that one example still works. It cannot say whether a change to the search helped or hurt overall. Every change to the condition-selection rule so far was justified by one named failing example (`docs/investigations/2026-12-planner-audit/history.md`).

The December 2026 audit built a yardstick to find out (`docs/investigations/2026-12-planner-audit/report.md`, section 3). It wrote six small worlds, planned every goal of one to three conditions from a pool of about ten, and compared each result with an exhaustive forward search. The audit measured, on the Rust port only, with an iteration limit of 20,000 and a wall-clock timeout per call: 311 of 623 solvable goals found, and 16 of 174 on the two movement worlds. A proposed tie-break rule gained 32 goals, all in the one world it was designed against, and lost 2 in another.

A second measurement followed (`docs/investigations/2026-12-planner-audit/modelling.md`). The courier problem was written four ways and planned with the unchanged planner: the direct way found 8 of 80 solvable goals, and folding travel into the actions found 62 of the same 80. How a problem is written can matter more than the search, and PlanT is meant for many kinds of problem. So the yardstick has to answer two questions, by type of problem: how well does the planner do, and which way of writing the problem works.

A third measurement followed (`docs/investigations/2026-12-planning-strategies/report.md`). On the same six worlds a repaired backward search found 478 of the 623 solvable goals and a forward search found all 623, and the two differed as much in how many impossible goals they proved and in what the search cost. ADR-0016 proposes that the host choose the search for each call and that strategies be judged by this yardstick. That ADR is not accepted and this change does not depend on it, but it adds a third question: how well does each way of calling the planner do. The yardstick answers it by measuring named configurations of the planner's options, of which this change records one.

That yardstick lives in a scratch harness outside the repository. It has to be in the repository, and repeatable, before the search is changed again, so that every later search change is judged on it.

## What Changes

- Add shared worlds under `fixtures/solve-rate/`: the audit's six hand-written worlds (lumberjack, kitchen, smith, blocks, courier, keys) as `.plant` files, and two maps of the tactics world from the planning strategies investigation, with 16 and 36 positions and every move at one fixed cost. The tactics world is the first game the library is being used for: one unit chooses where to stand, which skill to use, and on whom. Each world's goal pool is written in the same file, as named goals of one condition each. The measured goals are every combination of one to three pool conditions.
- Group the worlds by **type**, a kind of problem named for what makes it hard (use-up chains, restore and toggle, borrow and return, interfering goals, movement and carrying, movement with locks). Results are reported per type, not only in total.
- Let one **problem** be held in several **models**: the same situation and the same questions, written different ways. Every problem has a `plain` model, written the direct way. The courier problem starts with three more, from the audit's modelling run. A check rejects a model that changes which goals are possible, so a strategy cannot win by describing an easier problem.
- Record a **reference answer** for every measured goal as data beside the world: solvable with its least cost, impossible, or already true at the start. An exhaustive forward search of the world's reachable states produces it.
- Add a small tool, `tools/solve-rate/`, that generates the reference answers, checks that the recorded ones are not stale, and regenerates the baseline. It reads worlds with the TypeScript loader, as `tools/plugins/check_examples.ts` does. Its forward search is a test oracle and never becomes part of a library.
- Record the **bounds** as data: an explicit iteration limit and an explicit created-node limit per planning call. No wall-clock timeout and no cancellation is set, so no outcome depends on the clock.
- Record the **configurations** as data: a list of named ways of calling the planner, each a name and the planner options it sets. This change records one, `default`, which sets none. A planning strategy or any other option set is measured later by adding a configuration, with no change to any runner if every port already has the option. Every configuration plans under the same bounds.
- Record a **baseline** per world and configuration: the goals the planner solves in that configuration under those bounds.
- Every port's normal test run plans every measured goal in every configuration and compares the goals it solved with the baseline. A goal that was solved and is no longer fails the run. A goal that is newly solved also fails the run until the baseline is updated in the same change, so the boundary moves where a reviewer can see it. All three ports compare with the same baseline, so they must agree.
- Every returned plan is validated against the world's start state. One invalid plan fails the run. So does a plan for a goal the reference calls impossible, and a valid plan cheaper than the reference's least cost, because either proves the reference wrong.
- A plan that costs more than the reference's least cost does not fail the run. The design says plans are near-optimal, not optimal. The run reports how many solved goals met the least cost.
- Each run writes a machine-readable summary: per configuration, and within it per world and per type, and for each problem with several models a comparison of the models on the goals they share. Per world it gives the solvable goals, the goals solved, the impossible goals, how many of those the planner reported as failures, the failures by kind, and the totals. It is written whether or not the comparison passes, so a candidate search can be measured before its baseline exists.
- The summary carries the four figures a way of calling the planner is judged on: goals solved, solved goals at least cost, impossible goals reported exhausted, and the cost of the search. Beside the impossible goals reported exhausted it gives the solvable goals reported exhausted, because exhaustion proves a goal impossible only when that second count is zero. Search cost is two counts, nodes expanded and nodes created, which are the same in every run and every port. No time is recorded.
- When there is more than one configuration, the summary compares them per type: the goals every configuration solved, and each configuration's search cost on those goals only.
- A world is rejected when an exhaustive ground search cannot judge it: an operator parameter that no precondition binds (ADR-0005), a cost that is not a whole number, or more reachable states than a recorded limit.
- Add a `solve-rate-validation` workflow for the tool and the fixture.
- Add an ADR recording that search changes are judged on this measurement, and that the forward search is an oracle in a tool, not a second planner.

The baseline is generated under the recorded bounds by a task of this change. The audit's figures above are motivation only. They were measured under other bounds and on one port, and no requirement repeats them.

No library code changes. No public API changes in any port.

## Capabilities

### New Capabilities

- `solve-rate-measurement`: the shared worlds and goal pools, the reference answer for every goal, the recorded bounds and configurations, the baseline of solved goals that every port's test run is compared with, the plan checks, and the summary each run writes.

### Modified Capabilities

- `repository-layout`: adds the validation workflow for the solve-rate tool and its fixture. No existing requirement changes.

## Impact

- Shared inputs: a new `fixtures/solve-rate/` with a `README.md` that gives the format, as `fixtures/language/` and `fixtures/search-trace/` have. The copies under `docs/investigations/2026-12-planner-audit/worlds/` stay as the audit's record and are not edited.
- Tools: a new `tools/solve-rate/` (Node), a fourth folder under `tools/`. It imports the TypeScript port's sources and nothing else, and nothing depends on it.
- Tests: one new runner in each port's test suite, in the language layer's tests, because that is the only layer that can both load `.plant` text and plan. The TypeScript test command gains a write grant for one output folder, for the summary.
- CI: a new `solve-rate-validation.yml`. The three language workflows already run on any `fixtures/**` change. Each uploads its summary.
- Documents: a new ADR; root `CLAUDE.md` (documentation map, `fixtures/`, `tools/`, CI, capability list); `openspec/config.yaml` (a rule that a change to the search reports its baseline diff); one sentence in `docs/designs/planner.md`'s "Completeness Boundary" pointing to the measurement. No number is copied into the design, and no guide changes.
- Test time: every port's normal test run grows by the cost of about 1,500 bounded planning calls for each configuration (the audit planned 979 goals over the six worlds and 406 more over the three extra courier models, and the two tactics maps have 104). Design decision 6 sets the budget (60 seconds per port, for all configurations together) and the starting bounds (1,000 iterations and 100,000 created nodes per call). A later change that adds a configuration adds as many calls again and reports the new run time.
- Release: none. The change adds tests, fixtures, and a tool, so the pull request is typed `test` and no package is published.
- ADRs: relies on ADR-0001 (the search this measures), ADR-0002 (a tripped bound is a failure value with its kind, which is what the measurement counts), ADR-0004 (one behaviour across ports, shared inputs at the root), ADR-0005 (why an unbound parameter cannot be judged by a ground search), and ADR-0011 (the `.plant` format the worlds are written in). It follows the tool pattern of ADR-0013 and ADR-0015. It adds one new ADR and supersedes none. It does not rely on ADR-0016 or ADR-0017, which are proposed: configurations measure option sets the planner already has, and a strategy is measured the same way if those ADRs are accepted.

### Prerequisites and order

Two other changes must be applied and archived first:

1. `deterministic-candidate-order`. Without it, an outcome decided by a bound can differ between runs and between ports, so no baseline would hold.
2. `created-node-limit`. Without it, a call can exhaust memory before it reaches the iteration limit.

`deterministic-candidate-order` asks in its own tasks to be archived before `created-node-limit`, so the order is: `deterministic-candidate-order`, then `created-node-limit`, then this change. Any change to the search itself, such as `revisit-condition-selection`, is applied after this one is archived, and reports its effect on the baseline.

The world files, the tool, and the reference answers do not use the planner, so task groups 1 and 2 can be applied before the prerequisites land. The bounds and the baseline cannot.

## Out of Scope

- Any change to the search, its options, or its completeness boundary.
- Generated or random worlds. Every world is hand-written and committed.
- Timing and memory figures. Those belong to `benchmarking`. Search cost is reported here in counts only, so work a strategy does outside its node counts, such as listing ground steps before it searches, is not measured.
- Any configuration other than `default`. This change adds the mechanism and one configuration. A configuration for an option such as `branchOverTiedConditions`, or for a planning strategy, arrives with the change that wants it measured.
- Any planning strategy, and any change to the planner's options. A strategy option exists only if ADR-0016 is accepted and a later change adds it.
- Making a strategy's declared guarantees fail the run when the counts contradict them. The summary carries the counts; the check belongs with the change that adds strategies and their declarations.
- Worlds the exhaustive search cannot judge: hundreds of objects that are alike, large maps, and costs the host computes. The planning strategies investigation found that these are where a forward search loses, so a yardstick without them favours it. They need another source of reference answers, which is separate work. The two tactics maps in this change are the small ones with fixed move costs. The 100- and 400-position maps and the moves priced by distance stay out.
- The modelling guide. This change makes modelling strategies measurable; writing them up by type is the change `modelling-guide-by-world-type`.
- Types with no world yet, such as worlds with many facts or long plans. A type arrives with its first problem.
- Exploring why the movement worlds do badly, or how to fix them. The courier and keys worlds are measured here; the exploration is separate work.
- A forward-search planner in any library. The oracle stays in `tools/`.
- Enforcing least cost.
- Correcting the documents the audit found wrong (`report.md`, recommendation 7). That is separate work.
