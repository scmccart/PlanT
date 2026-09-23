# Epic 06 — Scenario Test Corpus: Technical Design

> **Epic**: [`docs/epics/06-scenario-test-corpus.md`](../epics/06-scenario-test-corpus.md)
> **Status**: Implemented
> **Superseded in part by**: [Epic 12 — Post-Port Correctness and Hardening](12-post-port-hardening-design.md) — corpus format and coverage
> **Date**: 2026-07-06
> **Superseded in part by**: [`docs/designs/14-regression-completeness-step-reuse-design.md`](14-regression-completeness-step-reuse-design.md) — corpus coverage of regression completeness, and the `options` grammar
> **Superseded in part by**: [`docs/designs/16-complete-clobber-check-disequality-constraints-design.md`](16-complete-clobber-check-disequality-constraints-design.md) — corpus coverage of the clobber check, and the `expect` grammar

Depends on the Epic 04 and 05 designs (Draft): scenario expectations are expressed against the
planner's `Result<PlanningSuccess, PlanningFailure>` surface and verified through `Plan.Simulate`.

---

## Goals

- A declarative JSON scenario format that fully describes a planning problem — facts, schemas,
  goal, planner options — and its expected outcome, with no per-scenario test code.
- Expected outcomes covering: a successful plan (exact steps or properties), goal already
  satisfied, a planning failure with its kind, and a schema-registration rejection with its
  error kinds.
- Property-based expectations (length, cost bound, goal-satisfaction-by-simulation) where several
  plans are equally acceptable, so legitimate nondeterminism never forces brittle exact matches.
- Auto-discovery: dropping a `.json` file into the corpus directory adds a test; a mismatch fails
  the build naming the scenario file and the divergence.
- Coverage pinning the design's guarantees: the worked domains (firewood, kettle, blocks world),
  binding-sensitive cases, standardize-apart collisions, clobber/soundness cases, and every
  failure kind.
- A format document good enough that a contributor adds a case without reading planner source.

## Non-Goals

- Testing *library internals* — the corpus exercises only the public surface end to end; unit
  tests (Epics 01–05) own internals.
- Computed (host-function) costs in scenario data — a data file cannot carry a function; corpus
  schemas use static costs only. Computed-cost behavior stays in Epic 04's unit tests.
- Host candidate-ordering strategies — `IComparer<GroundFact>` is code; ordering-sensitive
  behavior stays in unit tests. (Corpus scenarios must therefore hold under default ordering.)
- A public scenario-loading API — the format, parser, and runner live in the test tree and ship
  to nobody. Promoting the format to a supported interchange format would be a new decision.

---

## Architecture Overview

A new test project keeps the corpus and its loader isolated from the unit-test suite: the corpus
is the *acceptance* layer, the data files stay language-neutral (the planner design's conformance
-corpus idea, scoped to one implementation today), and the loader's little parser never leaks
into `PlanT.Tests`.

| Project / Module | Role in this epic |
|------------------|-------------------|
| `tests/PlanT.ScenarioTests/` (new project) | Corpus runner: term/scenario parser, expectation checker, xUnit theory. Added to `PlanT.slnx`. |
| `tests/PlanT.ScenarioTests/Corpus/**/*.json` | The scenario data files, copied to output (`Content` + `CopyToOutputDirectory=PreserveNewest`), organized by area (`Domains/`, `Bindings/`, `Soundness/`, `Failures/`, `Validation/`). |
| `tests/PlanT.ScenarioTests/FORMAT.md` | The contributor-facing format specification. |

Cross-cutting: JSON is parsed with `System.Text.Json` (in-box on net10.0 — the zero-package-
dependency rule holds; the test project itself gains no new packages beyond the existing xUnit
stack). CI needs no changes: `dotnet test PlanT.slnx` picks the project up, and the `tests/**`
path filter already triggers the workflow on corpus edits.

---

## Key Types and Interfaces

All types are `internal` to the runner project.

### New Types

| Type | Kind | Project | Purpose |
|------|------|---------|---------|
| `TermParser` | static class | PlanT.ScenarioTests | Parses the compact term syntax (`mature(?tree)`) into `Fact`/`Term` values. |
| `Scenario` | sealed record | PlanT.ScenarioTests | Deserialized scenario: name, facts, schemas, goal, options, expectation. |
| `Expectation` | abstract record (closed) | PlanT.ScenarioTests | `ExpectPlan`, `ExpectAlreadySatisfied`, `ExpectPlanningFailure`, `ExpectSchemaRejection`. |
| `ScenarioLoader` | static class | PlanT.ScenarioTests | Discovers `Corpus/**/*.json`, deserializes, reports malformed files as failing tests. |
| `CorpusTests` | test class | PlanT.ScenarioTests | The single `[Theory]` running every scenario. |

### The scenario format

Compact term strings keep files writable and diff-able; the grammar is four rules:

```text
term     := functor [ "(" arg { "," arg } ")" ]     // zero-arity: bare functor
arg      := variable | constant
variable := "?" identifier
constant := identifier (string) | integer (long) | decimal (double) | "true" | "false" (bool)
```

```json
{
  "name": "firewood-basic",
  "description": "The planner design's worked trace, pinned end to end.",
  "facts": ["mature(oak3)", "mature(birch7)", "axeAvailable"],
  "schemas": [
    { "name": "GetAxe", "preconditions": ["axeAvailable"], "add": ["hasAxe"], "cost": 2 },
    { "name": "ChopLog", "parameters": ["?tree"],
      "preconditions": ["mature(?tree)", "hasAxe"],
      "add": ["log(?tree)", "felled(?tree)"], "delete": ["mature(?tree)"], "cost": 4 },
    { "name": "MakeFirewood", "parameters": ["?log"],
      "preconditions": ["log(?log)"], "add": ["hasFirewood"], "cost": 1 }
  ],
  "goal": ["hasFirewood"],
  "options": { "maxIterations": 10000 },
  "expect": { "kind": "plan", "steps": ["GetAxe", "ChopLog(oak3)", "MakeFirewood(oak3)"], "totalCost": 7 }
}
```

Expectation shapes (`kind` discriminates):

| Kind | Fields | Meaning |
|------|--------|---------|
| `plan` | `steps` (exact, ordered, ground) and/or `length`, `maxTotalCost`, `totalCost` | Exact match when `steps` present; otherwise property assertions. **Every** `plan` expectation additionally simulates the returned plan from the scenario facts and asserts the goal holds — soundness is checked on every success case for free. |
| `alreadySatisfied` | — | Planner returns the empty plan (cost 0, zero steps). |
| `failure` | `failureKind` (`searchExhausted` \| `iterationLimitReached` \| `timeoutReached`) | Planning fails with that kind. |
| `schemaRejection` | `errorKinds` (e.g. `["unboundEffectVariable"]`) | `SchemaSet.Create` fails carrying at least these kinds. |

### Design decisions

1. **JSON with compact term strings, parser in the test tree.** JSON needs no package
   (`System.Text.Json` is BCL); YAML would add a dependency for cosmetic gain. Structured JSON
   terms (`{"functor": "mature", "args": …}`) were rejected as unwritable — a scenario is read
   and written by humans, and `"mature(?tree)"` is the notation every design doc already uses.
   Constants type themselves by lexical shape (identifier → string, `42` → long, `4.5` → double,
   `true`/`false` → bool), matching Epic 01's constant hierarchy; anything else is a parse error
   naming file, string, and position.
2. **Nondeterminism tolerance is opt-in per scenario, not global.** Exact `steps` where the
   domain admits one best plan; `length`/`maxTotalCost` properties where several are acceptable
   (the epic's requirement). The simulate-and-check-goal assertion runs in both modes, so even a
   property-based expectation cannot pass with an unsound plan.
3. **Discovery is a directory glob at test time**: the theory's `MemberData` enumerates
   `Corpus/**/*.json` from the output directory — adding a file is adding a test, no runner
   changes (the epic's story verbatim). Scenario `name` must match its filename (checked) so
   failure output and file lookup never drift apart.
4. **A malformed scenario is a failing test, not a skipped one.** Parse and validation errors
   (unknown expectation kind, non-ground fact in `facts`, bad term syntax) surface as that file's
   test failure with the loader's message — a contributor's typo cannot silently drop coverage.
5. **Failure messages name the scenario and the divergence**: `Scenario 'Soundness/clobber-axe':
   expected plan [GetAxe, ChopLog(oak3)] but planner returned [ChopLog(oak3), GetAxe]` — the
   epic's "failing test naming the exact scenario that diverged".
6. **Planner options subset**: `maxIterations`, `timeoutMs`, `maxPlanLength` map onto
   `PlannerOptions`. Omitted options use library defaults, so the corpus also pins default
   behavior. `timeoutMs` scenarios are discouraged in the corpus (wall-clock flakiness); the
   timeout failure kind is instead pinned with a generous budget over a tiny problem where it
   cannot flake — or left to unit tests with a fake `TimeProvider` (see Open Questions).

---

## Data Flow / Sequence

### Use Case: Corpus run

1. `dotnet test` → `CorpusTests.Run(scenarioFile)` theory instance per JSON file.
2. Loader parses: facts → `GroundFact` via `TermParser` → `State.From`; schemas →
   `OperatorSchema` → `SchemaSet.Create`; goal → `Goal.Of`; options → `PlannerOptions`.
3. For `schemaRejection` expectations, the `SchemaSet.Create` failure is the asserted outcome and
   the run stops there; otherwise a valid `SchemaSet` is required.
4. `Planner.Plan(state, schemas, goal, options)` runs; the expectation checker compares outcome
   shape, then (for plans) simulates via `Plan.Simulate` and asserts goal satisfaction.
5. Any divergence throws an xUnit assertion naming scenario and difference.

### Use Case: Contributor adds a case

1. Copy a neighbouring file under the right `Corpus/` area, edit facts/schemas/goal/expect per
   `FORMAT.md`.
2. `dotnet test --filter FullyQualifiedName~CorpusTests` — the new file is already a test.

---

## Corpus Coverage Plan

The initial corpus (file-level checklist, one behavior per file):

- **Domains/**: `firewood-basic` (the worked trace), `firewood-choice` (property-based: two
  equal-cost trees), `kettle-boiling`, `blocks-world-stack` (multi-step regression),
  `blocks-world-sussman` (the classic interference case — property-based).
- **Bindings/**: multiple candidates with cost preference; shared variable across preconditions
  and effects threading into the plan; same schema instantiated twice in one plan
  (standardize-apart collision — two `ChopLog` steps binding different trees); goal with
  existential variable.
- **Soundness/**: a domain where a naive planner returns a clobbered plan (delete effect
  destroying a protected condition) — expected outcome is the *longer sound* plan or a specific
  failure; conservative-clobber case pinned as pruned.
- **Failures/**: unsolvable goal (`searchExhausted`), iteration bound (`iterationLimitReached`
  with a tiny cap on a solvable problem), plan-length bound (exhaustion with the cap set below
  the shortest plan), `alreadySatisfied`.
- **Validation/**: each `SchemaValidationErrorKind` (unbound effect variable, duplicate
  signature, unused parameter), plus a multi-error file asserting all kinds arrive at once.

---

## Error Handling Strategy

- **New error cases**: none in the library — this epic is pure test infrastructure.
- **Error production boundaries**: loader/parser errors are runner-internal and surface as test
  failures (decision 4); expectation mismatches are xUnit assertion failures.
- **User-visible failures**: the test failure message is the product — scenario name + expected
  vs. actual, rendered with `Plan.ToString()` for readability but *compared* structurally.

---

## Testing Approach

The corpus **is** the testing; what needs its own tests is the runner's parser:

- **Unit tests** (inside PlanT.ScenarioTests): `TermParser` grammar matrix — each constant type,
  variables, zero-arity, nested parens rejected (flat terms only), malformed input errors with
  position; expectation deserialization per kind; filename/name mismatch detection.
- **Meta-test**: corpus directory is non-empty and every area folder contains at least one file —
  guards against a glob/`Content`-item regression silently running zero scenarios.
- **Architecture tests**: none needed (test project; layering rules govern `src/` only).

---

## Open Questions

Decisions that must be made before or during implementation. Every row must be `Resolved` (with
the decision recorded) or `Deferred` (with a note) before this design can be approved.

| # | Question | Status |
|---|----------|--------|
| 1 | **Separate `PlanT.ScenarioTests` project vs. a `Scenarios/` folder in `PlanT.Tests`?** | Resolved — **separate project**: loader/parser isolated from unit tests, corpus keeps its language-neutral acceptance identity. |
| 2 | **Compact term strings vs. structured JSON terms?** | Resolved — **compact strings** (`"mature(?tree)"`) with the documented grammar and lexical-shape constant typing (decision 1). |
| 3 | **Timeout coverage in the corpus?** | Resolved — **unit tests via fake `TimeProvider`** (Epic 04) pin `timeoutReached`; the corpus stays free of timing-sensitive cases. Recorded as a deliberate deviation from the epic's letter, honoring its intent. |
