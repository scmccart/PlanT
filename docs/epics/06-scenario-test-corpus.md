# Epic 06 — Scenario Test Corpus

> **Status**: Implemented
> **Superseded in part by**: [Epic 12 — Post-Port Correctness and Hardening](12-post-port-hardening.md) — feature Corpus Coverage
> **Superseded in part by**: [Epic 14 — Regression Completeness: Step Reuse](14-regression-completeness-step-reuse.md) — feature Corpus Coverage
> **Superseded in part by**: [Epic 16 — Complete Clobber Check Through Disequality Constraints](16-complete-clobber-check-disequality-constraints.md) — feature Corpus Coverage

Delivers a declarative corpus of planning scenarios that pins down the behaviors the design
guarantees: planning problems and expected outcomes expressed as data files, discovered and run
automatically by the test suite. The corpus is the library's acceptance-level safety net — a
behavioral regression is a failing test naming the exact scenario that diverged. Depends on
Epics 01–05 (the corpus exercises the full stack).

## Features

### Feature: Declarative Problem Format

Defines a data format that fully describes a planning problem and its expected outcome without
writing test code.

- As a developer, I can express a complete problem — facts, operator schemas, goal, planner
  options — as a data file, with no code required per scenario
- As a developer, I can express the expected outcome: a successful plan (steps, bindings, cost),
  goal-already-satisfied, or a failure with its expected failure kind
- As a developer, the format tolerates legitimate nondeterminism: where several plans are equally
  acceptable, the expectation can state properties (length, cost, goal satisfaction) instead of
  an exact step sequence
- As a developer, the format is documented well enough that a contributor can add a case without
  reading the planner's implementation

### Feature: Corpus Coverage

Populates the corpus with cases that pin down the behaviors the design guarantees.

- As a developer, the corpus includes the worked domains from the design and reference docs
  (e.g. firewood/kettle-style domains, blocks world)
- As a developer, the corpus covers binding-sensitive cases: multiple candidate objects, shared
  variables across preconditions and effects, and standardize-apart collision cases
- As a developer, the corpus covers failure behavior: unsolvable goals, iteration/timeout/plan
  length bounds tripping, and schema validation rejections
- As a developer, the corpus covers plan soundness cases where a naive planner would return a
  clobbered plan

### Feature: Runner Integration

Makes the corpus executable as part of the normal test run.

- As a developer, the test suite loads and runs every corpus case, and a mismatch fails the
  build with a message naming the case and the divergence
- As a developer, adding a corpus file requires no runner code changes — cases are discovered
  automatically
