# Proposal

## Why

A model can hold a number, such as `hp(goblin, 10)`, but no operator can ask whether it is large enough or change it. The first intended host, a real-time tactics game, plans over health, ammunition, range and cooldowns. Numbers are wanted for what they let a model say, whether or not they make planning faster. [ADR-0021](../../../docs/adr/0021-operators-can-compare-and-change-numbers.md) proposes how, and forward progression makes it practical, because every value in its states is known.

## What Changes

- **Operators and goals can compare numbers**, with `<`, `<=`, `>` and `>=`.
- **An operator can add a fact with a computed number**, using `+` and `-`.

  ```
  operator Shoot(?e)
      needs hp(?e, ?h), ammo(?a), ?a >= 1
      adds hp(?e, ?h - 3), ammo(?a - 1)
      drops hp(?e, ?h), ammo(?a).

  down ?- hp(goblin, ?h), ?h <= 0.
  ```

- **Facts, states and plans hold numbers, never sums.** A sum is worked out when a step is made.
- **`forward` and `forwardFast` plan with them. `backward` refuses the model** before it searches, naming the operator or the goal. A model without comparisons or sums is not affected.
- **Forward progression finds steps as it needs them** in a model that computes numbers, because such a model may have no last step. Its estimate stays one that is never too high.
- **BREAKING (language, errors only):** some texts that fail to load today fail with a more exact error kind. No text that loads changes its meaning.
- The shared fixture gains a world type, "counting and thresholds", with one problem written with numbers and again with values as facts.

### Effect on the solve-rate measurement

No recorded world has a comparison or a sum, so no baseline moves and no goal is lost. The new type adds two worlds. Their figures for `default`, `forwardFast` and `backward` are recorded by this change, with one difference from other worlds: `backward` cannot plan the model with numbers, and its set there is empty.

ADR-0021 gives the figures of a throwaway search on a small skirmish: least costs agree with a search that uses no estimate, and the far enemy falls in 16 expansions instead of 235. It also shows the limits: a goal of three conditions took 1,200 expansions, above the fixture's bound of 500, and an impossible goal ran to a limit when supplies had no upper bound. The fixture's world is therefore written small and with bounded supplies, and the guide says why.

The new type as recorded, the same in all three ports (2026-12-29). Each model has 41 measured goals: 13 with a plan, 27 impossible, one that holds at the start.

| Model | Configuration | Goals solved | At least cost | Impossible goals proved | Nodes expanded | Nodes created |
|---|---|---|---|---|---|---|
| `skirmish.plain` | `default` | 13 | 13 | 27 | 977 | 2,342 |
| `skirmish.plain` | `forward-fast` | 13 | 13 | 27 | 171 | 651 |
| `skirmish.plain` | `backward` | refused | | | | |
| `skirmish.levels-as-facts` | `default` | 13 | 13 | 27 | 946 | 2,211 |
| `skirmish.levels-as-facts` | `forward-fast` | 13 | 13 | 27 | 171 | 624 |
| `skirmish.levels-as-facts` | `backward` | 2 | 2 | 0 | 19,013 | 32,978 |

**Speed decides nothing here.** The change goes ahead whether the model with numbers takes more or fewer expansions than the one with facts. Both are reported.

## Capabilities

### New Capabilities

- `numeric-conditions`: comparisons and sums, what they mean, when a model with them is accepted, and how each strategy treats one.

### Modified Capabilities

- `domain-language`: comparisons in `needs` and goals, sums in `adds`, their tokens, errors and canonical layout.
- `forward-planning`: setup and its limit in a model that computes.
- `plan-values`: validation of a goal with a comparison.
- `scenario-corpus`: comparisons and sums in the format, and the cases that pin them.
- `solve-rate-measurement`: the new world type, an exhaustive search that can count, and a configuration that cannot plan a world.
- `modelling-guidance`: a section for the new type.
- `language-server`: hover, formatting and completion of the new forms.
- `agent-plugin`: the skill covers them.

## Impact

- Code: operator schemas, goals, forward progression, plan simulation and validation in all three ports; the three loaders, writers and documents; `rust/crates/plant-language-server/`; public API records. The unification engine and the fact store do not change.
- Contract: ADR-0021 is accepted in this change's pull request, and ADR-0001 gets its amendment; `docs/designs/planner.md`; `docs/designs/language.md`; `corpus/FORMAT.md`; `fixtures/language/`; `fixtures/solve-rate/`.
- Tools and guides: `tools/solve-rate/`, `tools/visualizer/` (which plans with `backward`, so it shows the refusal), `docs/guide/`, the READMEs, and the skills under `plugins/src/`.
- Release: a feature in all three packages and the language server, so the next shared minor version (ADR-0007).
- ADRs: carries out ADR-0021. Amends ADR-0001, as that ADR states. Relies on ADR-0002, ADR-0004, ADR-0011, ADR-0016, ADR-0017, ADR-0018 and ADR-0019.
- Prerequisites: `forward-progression` and `declared-limits` are applied and archived. The deltas here build on their text.

## Out of Scope

- Backward regression over numbers.
- Multiplication, division, minimum and maximum. Healing up to a maximum takes two operators, one for each case. The guide shows it.
- Tests for equal and unequal, for numbers or for other constants.
- Sums in `cost`, in facts, in `needs` terms, in `drops`, in limits, or in a goal's facts.
- Host functions as conditions or effects.
- Validation that accepts a plan when a number has drifted but every comparison still holds.
- Showing a search with numbers in the visualizer.
