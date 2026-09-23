# Epic 06 — Scenario Test Corpus: Implementation Plan

> **Epic**: [`docs/epics/06-scenario-test-corpus.md`](../epics/06-scenario-test-corpus.md)
> **Design**: [`docs/designs/06-scenario-test-corpus-design.md`](../designs/06-scenario-test-corpus-design.md)
> **Status**: Implemented
> **Superseded in part by**: [Epic 12 — Post-Port Correctness and Hardening](12-post-port-hardening-plan.md) — corpus format and coverage
> **Superseded in part by**: [`docs/plans/14-regression-completeness-step-reuse-plan.md`](14-regression-completeness-step-reuse-plan.md) — corpus coverage of regression completeness and the `options` grammar
> **Superseded in part by**: [`docs/plans/16-complete-clobber-check-disequality-constraints-plan.md`](16-complete-clobber-check-disequality-constraints-plan.md) — corpus coverage of the clobber check, and the `expect` grammar

---

## Overview

Infrastructure first, then data: the term parser is the only genuinely fiddly code and lands
first with its own test matrix; the scenario model and loader build on it; the runner theory
turns loaded scenarios into tests. Only then is the corpus populated — in two waves, happy-path
domains/bindings and then soundness/failures/validation — because populating against a working
runner means every file is verified the moment it is written. All new code lives in the new
`tests/PlanT.ScenarioTests` project; the library itself is untouched. Every task keeps the
verification gates green.

---

## Verification Gates

Every task must leave the following passing before it is committed:

- `dotnet build PlanT.slnx`
- `dotnet test PlanT.slnx`
- `dotnet format PlanT.slnx --verify-no-changes`

---

## Task List

- [x] **Task 1: `PlanT.ScenarioTests` project and the term parser**
  Create the test project (xUnit v3 stack, `ProjectReference` to `PlanT`, added to
  `PlanT.slnx`) and implement `TermParser` for the design's four-rule grammar: bare functor,
  `functor(args)`, `?variable`, and constants typed by lexical shape (identifier → string,
  integer → long, decimal → double, `true`/`false` → bool). Parse errors name the input and
  position. Done: the grammar matrix passes — every constant type, variables, zero-arity,
  nested parens rejected (flat terms only), malformed inputs produce positioned errors.

- [x] **Task 2: Scenario model, loader, and `FORMAT.md`**
  Implement the `Scenario` record, the closed `Expectation` hierarchy (`ExpectPlan` with exact
  steps and/or `length`/`totalCost`/`maxTotalCost` properties, `ExpectAlreadySatisfied`,
  `ExpectPlanningFailure`, `ExpectSchemaRejection`), and `ScenarioLoader`: deserialize with
  `System.Text.Json`, validate (known expectation kind, ground facts, filename matches scenario
  `name`), and surface every malformed file as that file's failing test — never a skip. Write
  `FORMAT.md` documenting the grammar, the scenario shape, every expectation kind, and the
  options subset (`maxIterations`, `timeoutMs`, `maxPlanLength`). Done: deserialization tests
  per expectation kind pass, and each validation rule has a rejection test.
  Depends on: Task 1

- [x] **Task 3: Corpus runner and expectation checker**
  Implement `CorpusTests`: a single `[Theory]` whose `MemberData` enumerates `Corpus/**/*.json`
  from the output directory (`Content` + `PreserveNewest`), builds `State`/`SchemaSet`/`Goal`/
  `PlannerOptions` from the scenario, and checks the expectation — for `schemaRejection`, the
  `SchemaSet.Create` failure is the asserted outcome; for `plan`, exact or property assertions
  **plus** the mandatory simulate-and-check-goal soundness assertion via `Plan.Simulate`.
  Failure messages name the scenario and the divergence, rendering plans with `ToString` but
  comparing structurally. Include the meta-test (corpus non-empty; every area folder has at
  least one file) and a first smoke scenario (`firewood-basic`) proving the pipeline end to
  end. Done: the smoke scenario runs green as an auto-discovered test, and a deliberately
  broken copy demonstrates the divergence message shape before being deleted.
  Depends on: Task 2

- [x] **Task 4: Corpus wave 1 — domains and bindings**
  Populate `Corpus/Domains/` (`firewood-basic` finalized, `firewood-choice` property-based over
  two equal-cost trees, `kettle-boiling`, `blocks-world-stack`, `blocks-world-sussman`
  property-based) and `Corpus/Bindings/` (multiple candidates with cost preference; a shared
  variable threading preconditions → effects → plan; the same schema instantiated twice in one
  plan binding different objects — the standardize-apart collision; a goal with an existential
  variable). Done: every file passes under default candidate ordering, and each pins the
  behavior its design bullet names.
  Depends on: Task 3

- [x] **Task 5: Corpus wave 2 — soundness, failures, and validation**
  Populate `Corpus/Soundness/` (a domain where a naive planner returns a clobbered plan —
  expected outcome the longer sound plan; the conservative-clobber case pinned as pruned),
  `Corpus/Failures/` (unsolvable goal → `searchExhausted`; tiny iteration cap on a solvable
  problem → `iterationLimitReached`; length cap below the shortest plan → exhaustion;
  `alreadySatisfied`), and `Corpus/Validation/` (one file per `SchemaValidationErrorKind` plus
  a multi-error file asserting all kinds arrive at once). Done: every file passes and the
  epic's coverage checklist is fully ticked against the design's Corpus Coverage Plan.
  Depends on: Task 3

---

## Notes

- Tasks 4 and 5 are independent once the runner exists and can land in either order or in
  parallel.
- Non-negotiable design decisions: no `timeoutReached` scenarios in the corpus (pinned by
  Epic 04 unit tests with a fake `TimeProvider` — a recorded deviation from the epic's letter);
  static costs only in scenario data; every successful-plan expectation is also simulated to
  the goal; a malformed file fails, never skips.
- Corpus scenarios must hold under **default** candidate ordering — ordering-sensitive behavior
  belongs to Epic 04's unit tests, and a scenario that only passes under a specific ordering is
  a bug in the scenario.
- The blocks-world and kettle domains are new fixtures; keep them minimal (the corpus pins
  behavior, it is not a domain-modeling showcase) and reuse them in Epic 07's examples and
  Epic 09's game-scenario work where the shapes fit.
