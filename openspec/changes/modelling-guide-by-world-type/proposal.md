# Proposal

## Why

PlanT is meant for many kinds of problem, and a host has nowhere to look up how to write its kind or what to expect when it does. The advice that exists is scattered (workarounds inside the design's "Completeness Boundary", a few lines in the plugin's modelling reference) and none of it was measured before it was written down.

The December 2026 audit measured one piece of advice for the first time (`docs/investigations/2026-12-planner-audit/modelling.md`, Rust port, one second per call). The courier problem written the direct way found 8 of 80 solvable goals. Written with travel folded into the actions it found 62 of the same 80, with no change to the planner. Removing the path graph alone, which sounds like the same advice, found 8. Advice that sounds right and is not measured can be worth nothing.

The solve-rate fixture (change `solve-rate-yardstick`) can now hold several models of one problem and compare them on the same goals. This change uses it: a modelling guide organised by type of problem, in which every strategy is a measured model and every figure comes from the fixture.

## What Changes

- Add `docs/guide/modelling.md`, with one section for each world type in the solve-rate fixture. Each section says how to recognise the type in your own problem, shows the direct way of writing it, gives what the planner finds today, lists the strategies that were measured with their figures and what each costs the host, and says what is not known.
- **A strategy is advice only if it was measured.** A modelling strategy names the fixture model that measures it. A strategy that was tried and did not help is kept, with its figures, so nobody tries it again. An idea nobody has measured is listed apart, labelled as untested.
- **The figures cannot go stale.** The tables in the guide are generated from the fixture's recorded answers and baselines by the solve-rate tool, and its check fails when the guide and the fixture disagree. A change to the search that moves a baseline regenerates the guide in the same change.
- **Measure what the host can do around the planner**, not only how the problem is written. There are two kinds, and each uses the mechanism that fits it:
  - A single planning call that sets an option is a **configuration**, which `solve-rate-yardstick` already defines. This change adds two to the fixture's list: a plan-length limit, and `branchOverTiedConditions`. Every port measures them and every baseline pins them, as for any configuration.
  - A procedure of several planning calls is a **host strategy**, which this change adds. There is one: planning a goal's conditions one at a time and replanning from the state each plan leaves. The solve-rate tool measures it on every world and records the result beside the worlds.
- The yardstick asks a proposal that adds a configuration to give its counts per type beside those of `default`. They cannot exist before the yardstick does, so the task that adds the two configurations writes them into this proposal before the change is reviewed.
- **Try a strategy for every type.** Write candidate models for the types that have none (restore and toggle, borrow and return, movement with locks, position and target choice, and the two that mostly work, use-up chains and interfering goals), measure them, and keep each in the fixture as either a strategy that helps or one that was tried and did not.
- Where no strategy helps a type, the guide says so and gives the fallback.
- Every `.plant` example in the guide is taken from a fixture world or is loaded by a real loader in a check.
- The plugin's modelling reference is rewritten from the guide, so the two agree.

No library code changes, and no public API changes in any port.

## Capabilities

### New Capabilities

- `modelling-guidance`: the modelling guide by type of problem, the rule that a strategy is advice only when a fixture model, a configuration, or a recorded host-strategy measurement backs it, the generated figures, and the agreement between the guide and the plugin's modelling reference.

### Modified Capabilities

- `solve-rate-measurement`: adds the measurement of host strategies, which are procedures of more than one planning call, recorded as data beside the worlds and checked for staleness. The two new configurations are fixture data and need no new requirement.

## Impact

- Documents: a new `docs/guide/modelling.md`, linked from `docs/guide/concepts.md`, the READMEs, and the root `CLAUDE.md` documentation map. The workarounds in `docs/designs/planner.md`'s "Completeness Boundary" point to the guide instead of standing alone.
- Fixture: new strategy models under `fixtures/solve-rate/`, each with its reference answers and baseline, one new recorded file for the host strategy, and two new entries in `configurations.json` with their block in every baseline. Every port's solve-rate run measures the new models and the new configurations, so every port's test time grows with them: three configurations are three times the planning calls of one, inside the same budget.
- Tool: `tools/solve-rate/` gains a command that measures host strategies and a command that writes the guide's tables, and its check covers both.
- Plugin: `plugins/src/plugins/plant/skills/plant-language/references/modeling.md` is rewritten from the guide, and `plugins/dist/` is rebuilt.
- CI: `solve-rate-validation.yml` also runs when the guide changes. `plugins-validation.yml` is unchanged.
- Release: none. Documents, fixtures, and a tool.
- ADRs: relies on ADR-0013 (guidance is derived from the shared contract and its examples are checked by a real loader) and on the ADR that `solve-rate-yardstick` adds (advice and search changes are judged on the solve rate). It adds no ADR and supersedes none.
- Prerequisite: `solve-rate-yardstick` applied and archived, with its types, problems, and models. This change does not depend on `revisit-condition-selection`; whichever lands second regenerates the guide's tables.

## Out of Scope

- Any change to the search. If a type has no strategy that helps, this change says so; fixing it is separate work, as the movement exploration is.
- New world types. A type arrives in the fixture with its first problem, by its own change, and gets its guide section then.
- Kinds of problem the design defers: quantities and counters, time, and several agents.
- A lint in the language server that recognises a type or suggests a strategy.
- Correcting the wrong statements in existing documents. That is `completeness-boundary-corrections`.
- Measuring host strategies in every port. A host strategy is a sequence of planning calls in the `default` configuration, which every port already agrees on, so one implementation measures it. A configuration is different: it changes the call itself, and every port measures it.
