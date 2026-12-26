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

The guide's tables sit between marker comments. A new command of `tools/solve-rate/` writes them from the recorded reference answers, baselines (which hold every configuration), and host-strategy results, and `check` fails when the file differs from what the command would write. This is the plugin build's `build` and `check` pattern.

Each table carries a line naming the bounds it was measured under, taken from `bounds.json`.

Alternative: the guide links to the summary and quotes nothing. Rejected: a guide a reader has to cross-reference with a JSON file will not be read. Alternative: figures typed by hand with a test that compares them. Rejected: the generator is simpler than a parser for prose.

Consequence: any change that moves a baseline, such as `revisit-condition-selection`, must rerun the generator. The check tells it so.

### D3. Whether a strategy helped is decided by the numbers

A strategy is placed under "helps" when its model solves more of the problem's shared solvable goals than the plain model, and under "did not help" otherwise. A configuration or a host strategy changes the call and not the model, so it is compared on the type's plain models: it helps when it solves more of their solvable goals than the `default` configuration does. The generator writes the heading a strategy belongs under, so a baseline change can move a strategy from one to the other without anyone editing prose, and the check fails if the prose around it was not moved to match.

The measure is goals solved on shared goals under the fixture's bounds. It does not weigh plan cost or what the strategy costs the host; the section says those in words.

### D4. Configurations and host strategies

A host can change how it calls the planner in two ways. They are measured by two mechanisms, and the line between them is whether the change fits in one call.

**One call that sets options is a configuration.** `solve-rate-yardstick` defines configurations (its design decision 14): named sets of planner options in `fixtures/solve-rate/configurations.json`, measured by every port under the fixture's bounds and pinned in every baseline. This change adds two:

| Name | Options |
|---|---|
| `plan-length-limit` | `maxPlanLength` set to a fixed number |
| `branch-over-tied-conditions` | `branchOverTiedConditions` on |

`maxPlanLength` prunes the search and is not one of the fixture's bounds, so a configuration may set it. The number is the entry's own option value. Under it, an exhausted search shows only that no plan of that length exists, so the guide does not present this configuration's exhaustion counts as proof that a goal is impossible. Nothing new is built for these two: the yardstick's runners, baselines, summary sections and comparison already cover them.

After `revisit-condition-selection`, `maxSelectionRevisits: 0` can be added as a third configuration, by that change or a later one.

**A procedure of several calls is a host strategy.** It is defined in the fixture's README as a procedure a host can follow without knowing the answer. There is one to start:

| Name | Procedure |
|---|---|
| `one-condition-at-a-time` | Plan the goal's first condition from the start state. Apply the plan. Plan the next condition from the resulting state, and so on, in pool order. Solved when the final state satisfies every condition. |

Each of its calls is a call of the `default` configuration under the fixture's bounds, and the whole sequence is validated from the start state.

`one-condition-at-a-time` is the workaround the design already recommends first. It has never been measured. It can fail in two ways the guide must show: a single condition that cannot be planned, and a later plan that undoes an earlier condition.

The tool measures host strategies with the TypeScript port and records them in one file per world beside the baseline. The other ports do not repeat it: a host strategy is a sequence of `default` calls on which the ports already agree, call by call, through the baselines and the corpus.

Alternatives:

- **Measure host strategies in every port's test run.** Rejected: three runners for each strategy, and three times the test time, to confirm agreement that is already pinned.
- **Keep the two option-setting calls as host strategies, measured by the tool on one port.** This was the first draft, written before the yardstick had configurations. Rejected: it would leave two mechanisms for one thing, and the yardstick's design already rejects measuring an option on one port, because an option that changes the search is planner behaviour and the three ports must be shown to agree on it.
- **Make `one-condition-at-a-time` a configuration.** Not possible: a configuration is a set of options for one call, and this is several calls with a state carried between them.

### D5. Candidate models to write and measure

Every type gets at least one candidate strategy model. These are hypotheses. Each is written, checked for agreement with the plain model on what is possible, measured, and then listed under the heading its numbers earn.

| Type | Candidate | What it changes |
|---|---|---|
| `movement-and-carrying` | `go-anywhere`, `travel-folded-in`, `host-moves` | Already in the fixture from the audit |
| `movement-with-locks` | `travel-folded-in` | `Take`, `Leave`, `Unlock`, and `Lock` go to the room themselves; doors still gate where the agent can go |
| `restore-and-toggle` | `restore-folded-in` | An action that needs a clean pan washes it as part of the action |
| `restore-and-toggle` | `no-off-fact` | The stove is a single `stoveOn` fact; "off" is its absence, not a second fact |
| `borrow-and-return` | `tool-kept` | Taking the hammer is not modelled; a separate goal asks for it back |
| `use-up-chains` | `second-source` | A second, dearer way to make the scarce input, as the design's "add a second achiever" workaround suggests |
| `interfering-goals` | `no-hand` | Moving a block is one action, with no separate pick-up and put-down |
| `position-and-target-choice` | `no-two-moves` | A move uses up a `rested` fact that every other action restores, so two moves never follow each other |
| `position-and-target-choice` | `useful-positions-only` | The host lists only the positions that are safe or from which some skill reaches some target |

Both tactics candidates are written for both problems, `tactics-m` and `tactics-l`. `no-two-moves` is the planning strategies investigation's `worlds/rested/` model. On a repaired backward search it gave the same cheapest costs and was slower (its report, section 4), so it is expected under "did not help"; it has not been measured on today's planner. `useful-positions-only` is new.

The tactics section also says what the fixture does not measure for this type: moves priced by distance through the cost callback, and maps of 100 positions and more. It gives no figure for them and points to the investigation.

A candidate that cannot be written without changing which shared goals are possible is rejected by the fixture's check. That is recorded in the guide's untested part as "cannot be written as an equivalent model", with the reason. `tool-kept` and `no-off-fact` may end up there.

The list is a starting point. Whoever applies the change may add a candidate, and must measure it.

### D6. Examples

An example is either an excerpt of a fixture world, shown with its path, or an inline block tagged for checking. The tool's `check` loads every tagged inline block with the TypeScript loader, as `tools/plugins/check_examples.ts` does for skills, and verifies that every excerpt still matches its source file.

### D7. The plugin's modelling reference

`plugins/src/plugins/plant/skills/plant-language/references/modeling.md` is rewritten as a short form of the guide: the types, how to recognise each, and the strategies the guide lists as measured and helping, by the same names, with a pointer to the guide for figures. It quotes no figure, so it does not go stale when a baseline moves. A check compares its type and strategy names with the guide's.

When a baseline change moves a strategy out of "helps", that check fails until the plugin reference drops it.

### D8. Where the checks run

All of the checks in this change are parts of `tools/solve-rate/`'s `check` command, which `solve-rate-validation.yml` already runs. Its path filter gains `docs/guide/modelling.md` and the plugin's modelling reference.

## Risks / Trade-offs

- [The staleness check now plans every world under every host strategy, in CI] → It runs in one workflow, on one port. The task that adds it records the time; if it passes five minutes, the host strategies move to a separate job that runs only when the fixture, the tool, or `typescript/src/` changes.
- [Each new model adds planning calls to every port's test run] → The yardstick's budget and step-down rule apply. This change reports the new run time per port. If the budget is missed, the least informative "did not help" models are measured by the tool only, as host strategies are, and the spec is revised to say so before that is done.
- [Two more configurations make three times the planning calls, on every model, in every port] → The same budget covers all configurations together, and the task that adds them records each port's run time. A configuration cannot be moved to the tool, because every port measures every configuration. If the budget is missed after the yardstick's step-down rule, the less informative of the two is left out of this change and listed in the guide as untested.
- [A candidate helps on the fixture's small world and not on a host's real one] → Each section says the figures are for one small problem and names it. The guide is evidence, not a promise.
- [Seven types with one or two problems each is thin] → True, and stated in the guide's introduction. Adding problems is cheap and is the fixture's own process.
- [The guide and the fixed headings read stiffly] → Accepted for the checks they allow. The first part of each section is free prose.
- [Authors write the candidate models to win] → The fixture's rule that models agree on what is possible stops the obvious cheat. Reviewers check the "what it costs the host" paragraph against the model.

## Migration Plan

Nothing migrates. The guide is new. The workarounds in the design and in `concepts.md` stay, with a pointer to the guide, until a later edit removes the duplication.

## Open Questions

- Whether `plan-length-limit` should be measured at one fixed number or at a few. One is enough to start; the number is the configuration's option value and can be changed with a regeneration. A second number is a second configuration, with its cost in test time.
