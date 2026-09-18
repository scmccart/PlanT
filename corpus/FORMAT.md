# Scenario Corpus Format

This document specifies the JSON scenario format consumed by `CorpusTests`
(`corpus/**/*.json`). It is written for a contributor adding a case —
you should not need to read planner source to author a scenario.

A scenario file fully describes one planning problem — facts, schemas, goal, planner options —
and the outcome it must produce. Dropping a `.json` file into `Corpus/` adds a test; there is no
runner code to touch.

## The term grammar

Facts, preconditions, effects, goal conditions, and parameters are written as compact term
strings, not structured JSON, because that notation is what every design doc already uses:

```text
term     := functor [ "(" arg { "," arg } ")" ]     // zero-arity: bare functor
arg      := variable | constant
variable := "?" identifier
constant := identifier (string) | integer (long) | decimal (double) | "true" | "false" (bool)
```

- **Identifier**: a letter followed by letters/digits. Used for functor names, variable names,
  and any constant that isn't a number or `true`/`false`.
- **Constants type themselves by lexical shape**: `oak3` is a string, `42` is a `long`, `4.5` is a
  `double`, `true`/`false` is a `bool`. Negative numbers (`-3`, `-4.5`) are supported — costs and
  quantities need them.
- **Zero-arity facts are bare functors**: `axeAvailable` is a legal, zero-argument fact.
  `hasAxe()` (empty parentheses) is **rejected** — the grammar requires at least one `arg` once
  `(` opens; if a fact takes no arguments, write it as a bare functor, not empty parens.
- **Terms are flat — no nested compounds.** `f(g(x))` is a parse error, never a smaller term tree,
  because the underlying term model has no nested compounds by design (Epic 01). Every argument
  is a variable or a constant, never another fact.
- **Whitespace is tolerated** around arguments, commas, and parentheses: `at( agent , camp )`
  parses the same as `at(agent, camp)`.
- Every parse or validation error names the offending file and, where the problem is lexical, the
  character position — never a silent skip (see "Malformed files always fail," below).

Where facts must be **ground** (no variables) — the `facts` array, plan `steps` — a `?variable`
produces a validation error naming the offending variable. Where variables are allowed —
preconditions, effects, `goal` — they carry the usual meaning: existential quantification, shared
across a schema or a goal's conjunction wherever the same name repeats.

## Scenario shape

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

| Field | Type | Required | Meaning |
|---|---|---|---|
| `name` | string | yes | Must equal the file's name without the `.json` extension. A mismatch is a rejection — see below. |
| `description` | string | no | Free text; not interpreted. |
| `facts` | string[] | no (default `[]`) | Ground term strings — the initial `State`. |
| `schemas` | object[] | no (default `[]`) | Operator definitions; see "Schema shape" below. |
| `goal` | string[] | no (default `[]`) | Term strings, variables allowed — an existential conjunction. An empty goal is trivially satisfied. |
| `options` | object | no | A subset of `PlannerOptions`; see "Options" below. Every omitted field uses the library default. |
| `expect` | object | **yes** | The expected outcome; `kind` discriminates the shape — see "Expectation kinds" below. |

**An explicit `null` for an optional field is treated as omitted**, at every level (scenario,
schema, options, expect): `"delete": null` is the empty delete list, `"cost": null` is the default
cost, `"maxIterations": null` is the library default. This applies only to optional fields — a
`null` entry *inside* a list (e.g. `"facts": [null]`) or for a required field is still a
validation failure.

### Schema shape

```json
{ "name": "ChopLog", "parameters": ["?tree"],
  "preconditions": ["mature(?tree)", "hasAxe"],
  "add": ["log(?tree)", "felled(?tree)"], "delete": ["mature(?tree)"], "cost": 4 }
```

| Field | Type | Required | Meaning |
|---|---|---|---|
| `name` | string | yes | The schema's name; plan steps are identified by name/arity. |
| `parameters` | string[] | no (default `[]`) | Bare `?variable` tokens — no plain-constant or nested-term parameters. |
| `preconditions` | string[] | no (default `[]`) | Term strings, variables allowed. |
| `add` | string[] | no (default `[]`) | The add list. |
| `delete` | string[] | no (default `[]`) | The delete list. |
| `cost` | number \| object | no (default `1`) | Either a **static** cost (a plain number, finite and non-negative), or a `{ "fn": ... }` object naming a function from the fixed cost function registry below. |

The loader constructs each schema's local shape only (non-empty name); it does **not** call
`SchemaSet.Create` — cross-schema checks (unbound effect variables, duplicate signatures, unused
parameters, unbindable parameters) are the runner's job, at plan-time, so that a `schemaRejection`
scenario's broken schemas still load successfully as data.

### The cost function registry

A data file cannot carry arbitrary host code, but a schema's `cost` may name a function from a
**fixed registry** built into both runners, so that behavior needing a genuinely computed cost —
not just a static number — can still be pinned as data. The registry currently contains exactly
one function:

```json
{ "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": 5 }
```

| Field | Type | Required | Meaning |
|---|---|---|---|
| `fn` | string | yes | The registry function's name. Only `"goalVariableBound"` exists today; any other value is a validation failure. |
| `variable` | string | yes | A `?variable` token naming a **goal** variable to watch. It must occur in at least one `goal` condition; a variable absent from the goal is a validation failure. |
| `unbound` | number | yes | The cost returned when `variable` resolves to a variable (not yet pinned to a constant). Must be finite and non-negative. |
| `bound` | number | yes | The cost returned when `variable` resolves to a constant. Must be finite and non-negative. |

`goalVariableBound` resolves `variable` through the substitution the planner supplies and returns
`bound` when that resolves to a constant, `unbound` otherwise. Both runners call it under the
planner's two-phase cost evaluation contract (`docs/designs/planner.md`; documented on `ActionCost`
in `rust/crates/plant-planner/src/schema.rs`): once at regress time, with possibly-partial
bindings, and again at solution extraction, with every variable ground. Each reported plan step's
cost is the **extraction-time** (fully ground) value, and `totalCost` is their sum.

**Why `variable` must name a goal variable, not one of the schema's own parameters.** A cost
function is authored before its schema is standardized apart, and standardize-apart transfers the
cost untouched to every regress-time copy — so the function can never name its own schema's renamed
parameter (it would look up `?x` while the search binds `?x#7`, returning the same value at both
evaluation phases and pinning nothing). A **goal** variable is never renamed, only schemas are, so
it stays a stable identity a cost function can close over meaningfully across both phases.

### Options

| Field | Type | Default | Maps to |
|---|---|---|---|
| `maxIterations` | integer | `20000` | `PlannerOptions.MaxIterations` |
| `timeoutMs` | integer | unbounded | `PlannerOptions.Timeout` (milliseconds) |
| `maxPlanLength` | integer | unbounded | `PlannerOptions.MaxPlanLength` |
| `branchOverTiedConditions` | boolean | `false` | `PlannerOptions.BranchOverTiedConditions` (`branch_over_tied_conditions` in Rust) — expands every open condition tied for the fewest candidates instead of one; see ADR-0008 decision 5. |

Omitting `options` entirely, or omitting any one of its fields, uses that field's library default
— the corpus therefore also pins default behavior. `timeoutMs` scenarios are discouraged (see
"Non-goals," below).

### Expectation kinds

`expect.kind` discriminates the shape:

| Kind | Fields | Meaning |
|---|---|---|
| `plan` | `steps` (exact, ordered, ground plan-step strings, e.g. `"ChopLog(oak3)"`) and/or `length`, `totalCost`, `maxTotalCost` | The planner must return a plan. When `steps` is present it is matched exactly. Independently, any of `length` / `totalCost` / `maxTotalCost` present are checked as properties — several plans may be equally acceptable, so property assertions avoid brittle exact matches where the domain has more than one best plan. At least one of the four fields must be present. **Every `plan` expectation is also checked for soundness**: the runner simulates the returned plan from the scenario's facts (`Plan.Simulate`) and asserts the goal holds, regardless of which fields you specified — a property-based expectation cannot pass with an unsound plan. |
| `alreadySatisfied` | — | The goal already holds in the initial state; the planner must return the empty plan (zero steps, cost 0) and must report zero nodes expanded. |
| `failure` | `failureKind`: `"searchExhausted"` \| `"iterationLimitReached"` \| `"timeoutReached"` \| `"ungroundPlanStep"`; optionally `ungroundedSchema`, `ungroundedSymbol` | Planning must fail with exactly that `PlanningFailureKind`. (`"cancelled"` has no corpus mapping — cancellation is a host-driven concern, not a data-driven one, and never appears here.) |
| `schemaRejection` | `errorKinds`: array of `"unboundEffectVariable"` \| `"duplicateSchemaSignature"` \| `"unusedParameter"` \| `"unbindableParameter"` | `SchemaSet.Create` must fail, and its errors must carry at least these kinds. |

A plan step string (e.g. `"ChopLog(oak3)"`) parses exactly like a ground fact: the functor is the
schema name, the arguments are the ground arguments in schema-parameter order.

`ungroundedSchema` and `ungroundedSymbol` are **optional** string fields on `failure`, meaningful
only alongside `"failureKind": "ungroundPlanStep"`. When present, they are asserted against the
failure's `UngroundedStep` payload: `ungroundedSchema` against the schema name, `ungroundedSymbol`
against the first offending parameter's display form (e.g. `?to`). The offending item is always a
parameter, never a fact. Steps are checked in execution order. The earliest unground step's
preconditions were each resolved against the initial state or closed by an earlier, ground step,
so they are ground. Its effect variables must be parameters or precondition variables, and
parameters are checked first. `ungroundPlanStep` is reported only once the search is exhausted: an
unground solution is skipped, and a groundable solution found later is returned as the plan.
Either may be omitted independently — an omitted field is simply not asserted. Every existing
`failure` scenario stays valid unedited, since both fields default to absent. Supplying either
field alongside any `failureKind` other than `"ungroundPlanStep"` is a scenario-validation failure
(see "Malformed files always fail," below) — the fields have no meaning for any other kind.

## Malformed files always fail

A scenario file that fails to parse or fails validation is a **failing test**, never a skipped
one — a contributor's typo cannot silently drop coverage. This includes:

- Malformed JSON syntax.
- **Unknown properties, at any level** (top-level scenario, schema, options, or expect objects)
  are rejected, not silently ignored. A misspelled `"maxIteratons"` or `"step"` (instead of
  `"steps"`) fails loudly rather than being dropped on the floor.
- A bad term string anywhere (a fact, a goal condition, a schema list, a plan step) — the error
  names the offending string and, for lexical problems, the character position.
- A non-ground fact where groundness is required (the `facts` array, `expect.steps`).
- `name` not matching the file's name (without `.json`).
- An unknown `expect.kind`, or a `kind` missing fields its shape requires (e.g. `plan` with none
  of `steps`/`length`/`totalCost`/`maxTotalCost`; `failure` with no `failureKind`;
  `schemaRejection` with an empty or missing `errorKinds`).
- An unknown `failureKind` or `errorKinds` entry.
- `ungroundedSchema` or `ungroundedSymbol` present alongside a `failureKind` other than
  `"ungroundPlanStep"`.
- A schema parameter that isn't a `?variable` token, or a schema missing its `name`.
- A `cost` that isn't finite and non-negative.
- A `cost` object naming an unknown `fn`, missing one of `fn`/`variable`/`unbound`/`bound`, or
  carrying any property beyond those four.
- A `cost.variable` token that isn't a `?variable`, or a `cost.unbound`/`cost.bound` that isn't
  finite and non-negative.
- A `cost.variable` that does not occur in any `goal` condition. A typo such as `?gg` would
  otherwise stay unbound at both evaluation phases and silently pin nothing.

## Non-goals (by design)

- **Host cost functions remain out of scope.** A data file still cannot carry arbitrary host code.
  Scenarios may reference only the fixed named registry above, which exists specifically so the
  two-phase evaluation contract is pinned as data rather than by hand-mirrored unit tests.
- **Host candidate-ordering strategies.** `IComparer<GroundFact>` is code, not data. Corpus
  scenarios must hold under the **default** candidate ordering — an ordering-sensitive scenario is
  a bug in the scenario, not a fixture to special-case.
- **`timeoutMs` scenarios in the corpus.** Wall-clock-based tests are flaky by nature; the
  `timeoutReached` failure kind is instead pinned by Epic 04's unit tests using a fake
  `TimeProvider`. Avoid authoring `failure`/`timeoutReached` scenarios here.

## Authoring warning: goals that share a predicate with a delete list

From implementation experience while populating the corpus: **a goal condition that shares a
predicate with any schema's delete list — even via an unbound variable on a different operator —
will often exhaust under the conservative clobber check.** The clobber check rejects a candidate
regress move whenever one of its delete effects is merely *unifiable* with a condition the plan
still depends on, whether or not the two would ultimately bind to the same object. If your goal
(or an intermediate protected condition) uses a predicate that some schema's delete list also
uses, the search can find every such regress branch pruned, and fail to find a plan that
intuitively "obviously" exists.

If you want to pin this behavior, author it deliberately as a `failure`/`searchExhausted` case (or
restructure the domain so it does not depend on the pruned branch) — do not expect a "plan" case
sharing a predicate this way to pass by accident. Facts and predicates that are **bystanders** —
unrelated to every schema's delete list — are safe material for protected conditions and goals.

## Loader design notes (why some things work the way they do)

- The loader does not call `SchemaSet.Create`; it hands the runner raw, unregistered
  `OperatorSchema` values, so `schemaRejection` scenarios load as ordinary data and fail only where
  the design says they should — at registration, inside the runner.
- JSON is parsed with `System.Text.Json` (in-box on `net10.0`) — no new package dependency. Property
  names are case-sensitive camelCase, matching every example in this document exactly.
