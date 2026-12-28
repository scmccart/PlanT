# Design

## Context

See proposal.md for the motivation. What shapes the approach:

- After `solve-rate-yardstick`, the fixture groups worlds by type, holds several models of one problem, checks that the models agree on which goals are possible, and compares them on their shared goals. `tools/solve-rate/` already plans with the TypeScript port to write baselines.
- The audit's one modelling measurement (`docs/investigations/2026-12-planner-audit/modelling.md`) covers the courier problem only, on the Rust port, with a one-second limit per call. Its figures motivate this change and are not copied into the guide; the guide's figures come from the fixture under its recorded bounds.
- ADR-0013 already says guidance for agents is derived from the shared contract and that its examples are checked by a real loader. The same idea is applied here to a guide for people.
- Where guidance exists today: workarounds in `docs/designs/planner.md` "Completeness Boundary" and `docs/guide/concepts.md`, and the plugin's `plant-language/references/modeling.md`.

## Goals / Non-Goals

**Goals:**

- A host can find its kind of problem, see how to write it, and know what to expect, without reading the planner design.
- No figure in the guide can be wrong for longer than one failing check.
- A strategy that does not help is as visible as one that does.

**Non-Goals:**

- Making any type solvable that is not. The guide reports what is true.
- A complete list of problem kinds. The guide covers the types the fixture holds.

## Decisions

### D1. One section per type, in a fixed shape

Each section has the same parts, in this order:

1. **Is this your problem?** Two or three sentences in the host's words, and one small example.
2. **The direct way to write it.** An excerpt of the type's `plain` model.
3. **What to expect.** A generated table: solvable goals found, and how unsolvable goals are reported (exhausted, or ended at a bound).
4. **Measured: helps.** Each strategy with its model, configuration, or host strategy, a generated comparison (D3), and what it costs the host.
5. **Measured: did not help.** The same, for strategies that solved no more shared goals than the plain model.
6. **Untested.** Ideas nobody has measured, under a sentence that says so.
7. **If nothing helps.** The fallback: what to keep out of the planner, or how to split the goal.

The fixed headings are what make the checks in the spec possible. A check can find every strategy under a measured heading and look its model up; it cannot judge free prose.

Alternative: organise by strategy, with types as examples. Rejected: a host arrives knowing its problem, not the name of a strategy.

### D2. Figures are generated into the guide

The guide's tables sit between marker comments. A new command of `tools/solve-rate/` writes them from the recorded reference answers, baselines, and host-strategy results, and `check-guide` fails when the file differs from what the command would write. This is the plugin build's `build` and `check` pattern.

Each table carries a line naming the bounds it was measured under, taken from `bounds.json`.

Alternative: the guide links to the summary and quotes nothing. Rejected: a guide a reader has to cross-reference with a JSON file will not be read. Alternative: figures typed by hand with a test that compares them. Rejected: the generator is simpler than a parser for prose.

Consequence: any change that moves a baseline, such as `revisit-condition-selection`, must rerun the generator. The check tells it so.

### D3. Whether a strategy helped is decided by the numbers

A strategy is placed under "helps" when its model solves more of the problem's shared solvable goals than the plain model, and under "did not help" otherwise. A host strategy changes the call and not the model, so it is compared on the type's plain models: it helps when it solves more of their solvable goals than the `default` configuration does. The generator writes the tables and does not move prose. When the figures put a strategy under the other heading, the command and the check both fail, name the strategy, and say which heading it belongs under, and the author moves it.

The measure is goals solved on shared goals under the fixture's bounds. It does not weigh plan cost or what the strategy costs the host; the section says those in words.

### D4. Configurations and host strategies

*Revised 2026-12-27, approved by the user.* The first version made the two option-setting calls configurations, which every port measures on every model. Estimated on the CI runner, that took the TypeScript measurement to about 150 seconds against a budget of 60. The yardstick's step-down to 250 iterations was not open either: solved goals now need up to 138 iterations, and the limit may not go below four times that.

A **host strategy** is a way of calling the planner that a host can follow without knowing the answer. It is defined in the fixture's README. There are three to start:

| Name | What the host does |
|---|---|
| `one-condition-at-a-time` | Plan the goal's first condition from the start state. Apply the plan. Plan the next condition from the resulting state, and so on, in pool order. Solved when the final state satisfies every condition. |
| `plan-length-limit` | One call with `maxPlanLength` set to 10. |
| `branch-over-tied-conditions` | One call with `branchOverTiedConditions` on. |

Every call runs under the fixture's bounds, with every option the strategy does not name at its default.

The tool measures host strategies with the TypeScript port, on the plain model of each problem, and records them in one file per plain world beside the baseline. Only plain models, because the guide compares a host strategy with the `default` configuration on those (D3). A strategy on top of a strategy model is not compared anywhere.

The same file records how many of the world's impossible goals the `default` configuration reports as exhausted. The guide's "what to expect" table needs that count, and the baselines hold solved goals only.

`one-condition-at-a-time` is the workaround the design already recommends first. It has never been measured. It can fail in two ways the guide must show: a single condition that cannot be planned, and a later plan that undoes an earlier condition.

The plan-length limit is 10 because, on the plain models, 10 loses no goal that the default call solves, and 6 and 8 both do. That choice was made on the measured worlds, so the guide tells a host to pick a number that fits its own plans. Under the limit, an exhausted search shows only that no plan of that length exists, and the guide says so.

A **configuration** stays what the yardstick made it: options that every port measures and every baseline pins. This change adds none. What is given up is agreement between the ports, goal by goal, under the two options. The corpus still tests both options in every port, and a later change that makes one of them a default would be measured as a configuration.

Alternatives:

- **Raise the budget and measure both options in every port.** Rejected by the user for now: every test run gets slower, local ones included.
- **Measure host strategies in every port's test run.** Rejected: three runners for each strategy, and three times the test time.

### D5. Candidate models to write and measure

Every type gets at least one candidate strategy model. These are hypotheses. Each is written, checked for agreement with the plain model on what is possible, measured, and then listed under the heading its numbers earn.

| Type | Candidate | What it changes |
|---|---|---|
| `movement-and-carrying` | `go-anywhere`, `travel-folded-in`, `host-moves` | Already in the fixture from the audit |
| `movement-with-locks` | `travel-folded-in` | `Take`, `Leave`, `Unlock`, and `Lock` go to the room themselves; doors still gate where the agent can go |
| `restore-and-toggle` | `restore-folded-in` | An action that needs a clean pan washes it as part of the action |
| `restore-and-toggle` | `no-off-fact` | The stove is a single `stoveOn` fact; "off" is its absence, not a second fact |
| `borrow-and-return` | `tool-kept` | The hammer is not modelled; the host takes it and puts it back, and no goal can ask where it is |
| `use-up-chains` | `second-source` | A second, dearer way to make the scarce input, as the design's "add a second achiever" workaround suggests |
| `interfering-goals` | `no-hand` | Moving a block is one action, with no separate pick-up and put-down |
| `position-and-target-choice` | `no-two-moves` | A move uses up a `rested` fact that every other action restores, so two moves never follow each other |
| `position-and-target-choice` | `useful-positions-only` | The host lists only the positions that are safe or from which some skill reaches some target |

`no-two-moves` is written for both tactics problems, and `useful-positions-only` for `tactics-l` alone: every position of `tactics-m` is useful by this definition, so there the model would be the plain one. `no-two-moves` is the planning strategies investigation's `worlds/rested/` model. On a repaired backward search it gave the same cheapest costs and was slower (its report, section 4), so it is expected under "did not help"; it has not been measured on today's planner. `useful-positions-only` is new.

The tactics section also says what the fixture does not measure for this type: moves priced by distance through the cost callback, and maps of 100 positions and more. It gives no figure for them and points to the investigation.

A candidate that cannot be written without changing which shared goals are possible is rejected by the fixture's check. That is recorded in the guide's untested part as "cannot be written as an equivalent model", with the reason. `tool-kept` and `no-off-fact` may end up there.

The list is a starting point. Whoever applies the change may add a candidate, and must measure it.

### D6. Examples

An example is either an excerpt of a fixture world, shown with its path, or an inline block tagged for checking. The tool's `check-guide` loads every tagged inline block with the TypeScript loader, as `tools/plugins/check_examples.ts` does for skills, and verifies that every excerpt still matches its source file.

### D7. The plugin's modelling reference

`plugins/src/plugins/plant/skills/plant-language/references/modeling.md` gains a part that is a short form of the guide, in place of its list of shapes the planner finds hard. Its general rules for writing a domain stay. The new part has the types, how to recognise each, and the strategies the guide lists as measured and helping, by the same names, with a pointer to the guide for figures. It quotes no figure, so it does not go stale when a baseline moves. A check compares its type and strategy names with the guide's.

When a baseline change moves a strategy out of "helps", that check fails until the plugin reference drops it.

### D8. Where the checks run

`check` stays as it is, apart from accepting the new result files: it plans nothing and takes seconds. A second command, `check-guide`, holds every check this change adds. It measures the host strategies again, compares them with the recorded results, and checks the guide and the plugin's modelling reference. `solve-rate-validation.yml` runs both, and its path filter gains `docs/guide/modelling.md` and the plugin's modelling reference.

## Risks / Trade-offs

- [`check-guide` plans every plain world under every host strategy, in CI] → It runs in one workflow, on one port, in its own step. The task that adds it records the CI time; if it passes five minutes, it moves to a separate job.
- [Each new model adds planning calls to every port's test run] → This change reports the new measurement time per port, read from CI. If a port misses the yardstick's budget of 60 seconds, the budget is raised to what the measurement needs, as the user approved on 2026-12-27, and the fixture's README says the new number.
- [The ports could differ on a host strategy's option and nothing here would show it] → The corpus tests both options in every port. The guide's figures say they were measured on the TypeScript port.
- [A candidate helps on the fixture's small world and not on a host's real one] → Each section says the figures are for one small problem and names it. The guide is evidence, not a promise.
- [Seven types with one or two problems each is thin] → True, and stated in the guide's introduction. Adding problems is cheap and is the fixture's own process.
- [The guide and the fixed headings read stiffly] → Accepted for the checks they allow. The first part of each section is free prose.
- [Authors write the candidate models to win] → The fixture's rule that models agree on what is possible stops the obvious cheat. Reviewers check the "what it costs the host" paragraph against the model.

## Migration Plan

Nothing migrates. The guide is new. The workarounds in the design and in `concepts.md` stay, with a pointer to the guide, until a later edit removes the duplication.

## Open Questions

- Whether `plan-length-limit` should be measured at one fixed number or at a few. One is enough to start. A second number is a second host strategy, with its cost in the time `check-guide` takes.
