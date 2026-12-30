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

### Comparisons and sums

An item of a schema's `preconditions` or of the `goal` may be a comparison instead of a term, and an
argument in a schema's `add` list may be a sum. They are written as in the Planter language, and
[`planner.md`, "Numbers"](../docs/designs/planner.md#numbers) says what they mean:

```text
condition  := term | comparison                      // in "preconditions" and "goal"
comparison := expression ( "<" | "<=" | ">" | ">=" ) expression
expression := operand { ( "+" | "-" ) operand }
operand    := variable | integer | decimal
effect     := functor [ "(" effectArg { "," effectArg } ")" ]    // in "add"
effectArg  := constant | expression
```

```json
{ "name": "Shoot", "parameters": ["?e"],
  "preconditions": ["hp(?e, ?h)", "ammo(?a)", "?a >= 1"],
  "add": ["hp(?e, ?h - 3)", "ammo(?a - 1)"], "delete": ["hp(?e, ?h)", "ammo(?a)"] }
```

- An item that starts with `?`, `-` or a digit is a comparison.
- Directly after an operand, `+` and `-` are signs, whatever follows: `?a-1`, `?a -1` and `?a - 1`
  are the same sum. Where an operand is expected, a `-` before a digit begins a negative number:
  `?h - -5`.
- The terms and the comparisons of a list may stand in any order. The loader keeps each group in the
  order written.
- A comparison or a sum anywhere else is a validation failure: in `facts`, `delete`, a limit's
  `patterns` or a plan step.
- A variable of a comparison or a sum must occur in a term of the schema's `preconditions`, or of the
  `goal`. In a schema, registration says so, so it is a `schemaRejection` scenario. In the `goal` it
  is a validation failure of the file.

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
  "options": { "strategy": "backward", "maxIterations": 10000 },
  "expect": { "kind": "plan", "steps": ["GetAxe", "ChopLog(birch7)", "MakeFirewood(birch7)"], "totalCost": 7 }
}
```

| Field | Type | Required | Meaning |
|---|---|---|---|
| `name` | string | yes | Must equal the file's name without the `.json` extension. A mismatch is a rejection — see below. |
| `description` | string | no | Free text; not interpreted. |
| `facts` | string[] | no (default `[]`) | Ground term strings — the initial `State`. |
| `schemas` | object[] | no (default `[]`) | Operator definitions; see "Schema shape" below. |
| `limits` | object[] | no (default `[]`) | Limits the model states; see "Limit shape" below. |
| `goal` | string[] | no (default `[]`) | Term strings, variables allowed, and comparisons — an existential conjunction. An empty goal is trivially satisfied. |
| `options` | object | yes, unless `expect.kind` is `schemaRejection` | A subset of `PlannerOptions`; see "Options" below. It must name a `strategy`. Every other omitted field uses the library default. |
| `expect` | object | **yes** | The expected outcome; `kind` discriminates the shape — see "Expectation kinds" below. |

**An explicit `null` for an optional field is treated as omitted**, at every level (scenario,
schema, limit, options, expect): `"delete": null` is the empty delete list, `"cost": null` is the default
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
| `preconditions` | string[] | no (default `[]`) | Term strings, variables allowed, and comparisons. |
| `add` | string[] | no (default `[]`) | The add list. An argument may be a sum. |
| `delete` | string[] | no (default `[]`) | The delete list. |
| `cost` | number \| object | no (default `1`) | Either a **static** cost (a plain number, finite and non-negative), or a `{ "fn": ... }` object naming a function from the fixed cost function registry below. |

The loader constructs each schema's local shape only (non-empty name); it does **not** call
`SchemaSet.Create` — cross-schema checks (unbound effect variables, duplicate signatures, unused
parameters, unbindable parameters, unbound variables in comparisons and sums) are the runner's job, at plan-time, so that a `schemaRejection`
scenario's broken schemas still load successfully as data.

### Limit shape

A limit says that at most `count` facts match its patterns in any one state, for each value of its
key ([`planner.md`, "Limits"](../docs/designs/planner.md#limits)). An item is in one place or held:

```json
{ "count": 1, "key": ["?item"], "patterns": ["in(?item, ?room)", "holding(?item)"] }
```

| Field | Type | Required | Meaning |
|---|---|---|---|
| `count` | integer, 0 to 2147483647 | yes | How many facts may match. 0 loads, and registration rejects it. |
| `key` | string[] | no (default `[]`) | Bare `?variable` tokens. With none, the limit counts all matching facts together. |
| `patterns` | string[] | no (default `[]`) | Term strings, variables allowed. |

As with schemas, the loader does not judge a limit. Registration does, in the runner, so a malformed
one is a `schemaRejection` scenario.

### The cost function registry

A data file cannot carry arbitrary host code, but a schema's `cost` may name a function from a
**fixed registry** built into every runner, so that behavior needing a genuinely computed cost —
not just a static number — can still be pinned as data. The registry contains exactly
two functions, each of which reads one argument of the step:

```json
{ "fn": "argumentKnown", "parameter": "?x", "unknown": 1, "known": 5 }
{ "fn": "argumentPrice", "parameter": "?t", "prices": [["oak1", 9], ["oak2", 2]], "otherwise": 1 }
```

| Field | Type | Function | Meaning |
|---|---|---|---|
| `fn` | string | both | The function's name. Any other name is a validation failure. |
| `parameter` | string | both | A `?variable` token naming one of this schema's own `parameters`. |
| `known` | number | `argumentKnown` | The cost when the argument is a constant. |
| `unknown` | number | `argumentKnown` | The cost when the argument is not known yet. |
| `prices` | array | `argumentPrice` | Pairs of a constant, written as a term string, and the cost for it. A constant may be listed once. |
| `otherwise` | number | `argumentPrice` | The cost when the argument is not listed, or is not known yet. |

Every field of the named function is required, and a field of the other one is a validation failure.
Every cost must be finite and non-negative.

An argument can be unknown only under `backward`, which asks for a price when it adds a step to an
unfinished plan, and asks again once the plan is complete. The forward strategies ask once for each
step, with every argument known (`docs/designs/planner.md`). Each reported plan step's cost is the
one for its final arguments, and `totalCost` is their sum.

### Options

`strategy` names the search: `"forward"`, `"forwardFast"` or `"backward"`. It is **required** on
every scenario that calls the planner, so on every kind of expectation but `schemaRejection`. The
library's default strategy is therefore pinned by each port's own tests and not here. An option
that the named strategy does not read is a validation failure.

| Field | Type | Default | Maps to |
|---|---|---|---|
| `strategy` | string | none | `PlannerOptions.Strategy` |
| `maxGroundSteps` | integer, 0 or more | `500000` | **`forward` and `forwardFast` only.** `PlannerOptions.MaxGroundSteps`: how many ground steps a call may hold. |
| `maxIterations` | integer | `20000` | `PlannerOptions.MaxIterations` |
| `maxNodesCreated` | integer, 0 or more | `200000` | `PlannerOptions.MaxNodesCreated` (`max_nodes_created` in Rust, `maxNodesCreated` in TypeScript) — the cap on nodes pushed onto the open list, the root included; see ADR-0019. |
| `timeoutMs` | integer | unbounded | `PlannerOptions.Timeout` (milliseconds) |
| `maxPlanLength` | integer | unbounded | `PlannerOptions.MaxPlanLength` |
| `maxSelectionRevisits` | integer, 0 or more | unbounded | **`backward` only.** The strategy's `MaxSelectionRevisits` (`max_selection_revisits` in Rust, `maxSelectionRevisits` in TypeScript) — how many moves on a path may be made for a condition other than the preferred one; `0` runs the first pass alone, under the whole iteration cap; see ADR-0020. |
| `branchOverTiedConditions` | boolean | `false` | **`backward` only.** The strategy's `BranchOverTiedConditions` (`branch_over_tied_conditions` in Rust) — expands every open condition tied for the fewest candidates instead of one; see ADR-0008 decision 5. |

Omitting any field but `strategy` uses that field's library default — the corpus therefore also
pins default behavior. `timeoutMs` scenarios are discouraged (see
"Non-goals," below).

### Expectation kinds

`expect.kind` discriminates the shape:

| Kind | Fields | Meaning |
|---|---|---|
| `plan` | `steps` (exact, ordered, ground plan-step strings, e.g. `"ChopLog(oak3)"`) and/or `length`, `totalCost`, `maxTotalCost` | The planner must return a plan. When `steps` is present it is matched exactly. Independently, any of `length` / `totalCost` / `maxTotalCost` present are checked as properties — several plans may be equally acceptable, so property assertions avoid brittle exact matches where the domain has more than one best plan. At least one of the four fields must be present. **Every `plan` expectation is also checked for soundness**: the runner simulates the returned plan from the scenario's facts (`Plan.Simulate`) and asserts the goal holds, regardless of which fields you specified — a property-based expectation cannot pass with an unsound plan. |
| `alreadySatisfied` | — | The goal already holds in the initial state; the planner must return the empty plan (zero steps, cost 0) and must report zero nodes expanded. |
| `failure` | `failureKind`: `"searchExhausted"` \| `"iterationLimitReached"` \| `"nodeLimitReached"` \| `"timeoutReached"` \| `"ungroundPlanStep"` \| `"strategyCannotHandleModel"` \| `"groundStepLimitReached"` \| `"limitBroken"`; optionally `ungroundedSchema`, `ungroundedSymbol`; `refusedOperator`, `refusedParameter` and `refusedGoal` with `"strategyCannotHandleModel"`; `brokenLimit` with `"limitBroken"` or `"searchExhausted"`, and `brokenAtStep` with `"limitBroken"` | Planning must fail with exactly that `PlanningFailureKind`. (`"cancelled"` has no corpus mapping — cancellation is a host-driven concern, not a data-driven one, and never appears here.) When the kind is `"nodeLimitReached"`, the runner also requires the nodes-created diagnostic to equal the created-node limit the scenario ran under: its own `maxNodesCreated`, or `200000` when it sets none. When the kind is `"groundStepLimitReached"`, the runner requires the ground-steps diagnostic to equal the limit in force in the same way, and zero nodes expanded and created unless some schema adds a sum: steps are then made during the search. |
| `schemaRejection` | `errorKinds`: array of `"unboundEffectVariable"` \| `"duplicateSchemaSignature"` \| `"unusedParameter"` \| `"unbindableParameter"` \| `"unboundNumericVariable"` \| `"limitCountOutOfRange"` \| `"limitWithoutPattern"` \| `"limitKeyNotInPattern"` \| `"limitVariableShared"` | `SchemaSet.Create` must fail, and its errors must carry at least these kinds. |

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

With `"failureKind": "strategyCannotHandleModel"`, a scenario says what was refused, in one of three
ways. The fields are a validation failure in any other combination, and with any other kind:

| Fields | The refusal must name |
|---|---|
| `refusedOperator` (string) and `refusedParameter` (string) | That operator, and the parameter that no precondition binds, in its display form (e.g. `?to`) |
| `refusedOperator` alone | That operator, because it compares or computes numbers |
| `refusedGoal`: `true` | The goal and no operator, because the goal compares numbers |

The runner also requires zero nodes expanded and created.

`brokenLimit` and `brokenAtStep` are integers of 0 or more. `brokenLimit` is a position in the
scenario's `limits`, counted from 0, and must be the position of one. It is **required** with
`"limitBroken"`, optional with `"searchExhausted"`, and a validation failure with any other kind.
`brokenAtStep` is the position in the plan, counted from 0, of the step after which the limit broke.
It is meaningful only with `"limitBroken"`, and leaving it out says that the start facts break the
limit. The runner checks what is left out as well as what is there:

- `"searchExhausted"` with no `brokenLimit` requires a failure that names no limit, because a search
  gave the answer. With one, it requires that limit and zero nodes created.
- `"limitBroken"` with no `brokenAtStep` requires a failure that names no step, and zero nodes
  created.

### Every backward plan is planned forward too

A runner plans each scenario that names `backward` and expects a plan once more, with `forward` and
with the scenario's other options that `forward` reads. The scenario fails if the forward plan
costs more than the backward one, or if there is no forward plan. The one failure it accepts is
`strategyCannotHandleModel`, and only when some schema has a parameter that none of its
preconditions mentions.

### Optional node-count pin

A `plan` or `failure` expectation MAY carry an integer `nodesExpanded` of 0 or more. When present,
every runner asserts `diagnostics.nodesExpanded == nodesExpanded` exactly — and, because the checks
below exist, asserts it for more than the one run: under **eleven candidate orderings** for
`backward`, and from **both orders of the facts** for the forward strategies. `nodesExpanded` is malformed on `alreadySatisfied` (which already asserts zero nodes by
definition — the only value the field could legally carry there is the one that adds nothing) and
on `schemaRejection` (which never calls the planner at all); either is a validation failure (see
"Malformed files always fail," below), as is a non-integer or negative value.

```json
"expect": { "kind": "plan", "length": 3, "totalCost": 7, "nodesExpanded": 7 }
```

**Fact-order invariance under a forward strategy.** A forward strategy reads no candidate ordering,
and the order in which the start facts are given must not matter to it. For every scenario that names
one and carries `nodesExpanded`, a runner plans the problem again with the `facts` list reversed and
requires the same count. The failure message names the reversed run. The rest of this section is
about `backward`.

**Ordering invariance, checked by the runner.** A node count can depend on the order in which a
condition's matching facts are tried, and a host may supply any order, so a count that held under
one ordering only would pin that ordering rather than the search. For every scenario that names
`backward` and carries `nodesExpanded`, every runner plans the same problem under **eleven candidate orderings** and
require every one of them to report the pinned count:

1. the **default** ordering (no comparer supplied — the planner then tries matching facts in the
   canonical condition order, ascending, so this run returns what ordering 2 returns; it stays in
   the list as the run the scenario's own expectation is checked under);
2. the **canonical order**, ascending — the same structural, rendering-independent total order
   `docs/designs/planner.md` defines under "The Canonical Condition Order" (functor by Unicode
   scalar value, then arity, then arguments left to right: constants by kind — string, long,
   double, boolean — then by value, with `-0.0` equal to `0.0`), applied here over the scenario's
   ground initial-state facts (no `Variable` case is ever reached, since every initial fact is
   ground);
3. that same canonical order, **reversed**;
4. **eight seeded shuffles**, derived as specified below.

The plan-shape expectations (`steps`, `length`, `totalCost`, `maxTotalCost`) are checked only under
the default ordering, exactly as before this field existed — the eleven-ordering check applies only
to the node count, and only when `nodesExpanded` is present. A scenario whose count differs under
any of the eleven is a **scenario bug** in the same sense as this document's existing rule that a
corpus scenario must hold under the default candidate ordering (see "Non-goals," below): it carries
no `nodesExpanded` pin, and its `description` says which ordering disagreed. A runner's failure
message names the disagreeing ordering; for a shuffle, it also names the shuffle index and prints
the permutation, so the failure is reproducible by inspection in either language.

**A shuffle permutes the whole initial state once, not a query's candidate list.** The seam both
runners have for this is a *global total order over facts* — `PlannerOptions.CandidateOrdering`
(`IComparer<GroundFact>?`) in .NET, `PlannerOptions::with_candidate_ordering` /
`planter_fact_store::CandidateOrdering` in Rust — and a comparer is handed two facts and never sees a
candidate list, so a per-query permutation isn't expressible through it. Each shuffle therefore
permutes the scenario's initial-state fact list, taken in the canonical order above, and the
comparer orders any two facts by their positions in that permutation. Every query then draws its
candidates in an order induced by one global permutation. `j` below indexes the state's facts,
never a query's candidates. No new API is needed: a shuffle is a comparer keyed on each fact's
index in that shuffle's permutation, using the existing seam, so "no public type changes" holds.

**The eight shuffles are part of the shared contract, not per-runner draws** — a runner drawing its
own permutations would let a scenario pass in one language and fail in the other with a failure the
other side cannot reproduce. Both runners therefore implement the identical derivation below,
constant by constant:

- seed `s₀ = FNV-1a-64` (offset basis `0xCBF29CE484222325`, prime `0x100000001B3`) over the
  scenario's `name` field, encoded as UTF-8;
- for shuffle `i` in `0..8` (eight shuffles, indexed 0 through 7), `sᵢ = s₀ xor ((i + 1) ·
  0x9E3779B97F4A7C15)`, with both the multiplication and the xor wrapping on 64-bit unsigned
  arithmetic;
- if `sᵢ` is `0`, it is replaced by `0x9E3779B97F4A7C15` — xorshift64\* has `0` as a fixed point and
  would otherwise emit zeros forever, degenerating the shuffle to the identity permutation;
- the generator is xorshift64\*: `s ^= s >> 12; s ^= s << 25; s ^= s >> 27`, all on 64-bit unsigned
  integers with wrapping shifts, and each step's *output* is `s · 0x2545F4914F6CDD1D` (wrapping) —
  the state is advanced once per Fisher–Yates step below, and that step's output (not the seed, and
  not the pre-advance state) supplies its draw;
- the permutation is a **Fisher–Yates walk from the end**: starting from the canonically-ordered
  fact list, for `j` from `length − 1` down to `1`, advance the generator once to get `output`, then
  swap the element at position `j` with the element at position `output mod (j + 1)`.

**Renaming a pinned scenario re-draws its shuffles.** The seed is the scenario's `name` field —
which is also what a failure message reports — rather than its file path, because a scenario can
move between corpus directories without its behavior changing, and an editorial move should not
silently redraw eight permutations tied to a path. A rename, unlike a move, **does** change the
seed and therefore every shuffle: renaming a pinned scenario is a pin-revalidation event. Re-run it
and confirm the count still holds under all eleven orderings before committing the rename.

**Cost.** Checking a pin costs ten extra planning runs (the eleventh, default, ordering is the run
the scenario's own expectation already checks). This corpus's planner-calling scenarios run in
roughly 0.01–0.15 s each, so the added cost stays well inside a normal `dotnet test` / `cargo test`
run. If that ceases to hold, the shuffle count is the dial to turn; the three fixed orderings
(default, canonical ascending, canonical reversed) are the floor.

## Malformed files always fail

A scenario file that fails to parse or fails validation is a **failing test**, never a skipped
one — a contributor's typo cannot silently drop coverage. This includes:

- Malformed JSON syntax.
- **Unknown properties, at any level** (top-level scenario, schema, limit, options, or expect objects)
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
- A `cost` object naming an unknown `fn`, missing one of that function's fields, or carrying any
  other property.
- A `cost.parameter` that isn't a `?variable`, or that is not one of the schema's `parameters`.
- A cost inside a `cost` object that isn't finite and non-negative, or a `prices` entry that isn't a
  pair of a constant and a number, or that lists a constant twice.
- A scenario that calls the planner and names no `strategy`, or an unknown `strategy`.
- An option that the scenario's strategy does not read: `maxGroundSteps` under `backward`, or
  `maxSelectionRevisits` or `branchOverTiedConditions` under a forward strategy. The error names the
  option and the strategy.
- A comparison or a sum where none may stand, or a variable in a comparison of the `goal` that no
  term of the `goal` holds.
- A `"strategyCannotHandleModel"` failure that has neither `refusedOperator` nor `refusedGoal`, or
  both; `refusedParameter` without `refusedOperator`; a `refusedGoal` other than `true`; or any of
  the three with another kind.
- A limit with no `count`, or with one that isn't an integer from 0 to 2147483647, or whose `key`
  holds something that isn't a `?variable`.
- `brokenLimit` missing from a `"limitBroken"` failure, present with a kind other than
  `"limitBroken"` and `"searchExhausted"`, or not the position of one of the scenario's limits.
- `brokenAtStep` present with a kind other than `"limitBroken"`.
- A `maxNodesCreated`, `maxGroundSteps` or `maxSelectionRevisits` that isn't a non-negative integer (a fraction, e.g.
  `243.5`, or a negative value).
- A `nodesExpanded` that isn't a non-negative integer (a fraction, e.g. `4.5`, or a negative value).
- A `nodesExpanded` present alongside `expect.kind` `"alreadySatisfied"` or `"schemaRejection"` —
  see "Optional node-count pin," above.

## Non-goals (by design)

- **Host cost functions remain out of scope.** A data file still cannot carry arbitrary host code.
  Scenarios may reference only the fixed named registry above, which exists so that when a cost is
  asked for, and with which arguments, is pinned as data rather than by hand-mirrored unit tests.
- **Host candidate-ordering strategies.** `IComparer<GroundFact>` is code, not data. Corpus
  scenarios must hold under the **default** candidate ordering — the canonical condition order,
  ascending — and an ordering-sensitive scenario is a bug in the scenario, not a fixture to
  special-case. **The one exception** is a scenario whose `description` says it pins the default
  candidate order and is expected to change under another ordering. Those scenarios exist to pin
  the default itself: each appears twice, as two files that list the same facts in different
  orders and carry identical expectations (the `fact-order-*` scenarios and their `-swapped`
  twins). They carry no `nodesExpanded`, because that pin must hold under all eleven orderings.
- **`timeoutMs` scenarios in the corpus.** Wall-clock-based tests are flaky by nature; the
  `timeoutReached` failure kind is instead pinned by Epic 04's unit tests using a fake
  `TimeProvider`. Avoid authoring `failure`/`timeoutReached` scenarios here.

## A solvable goal can still exhaust

The clobber check no longer prunes a regress move merely because a delete effect shares a predicate
with a needed condition — since Epic 16 (ADR-0009), it prunes only when the two are forced to
denote the same fact, and otherwise records a constraint. A `searchExhausted` result on a goal that
looks solvable can still happen, but not for that reason: see
[`docs/designs/planner.md` § Completeness Boundary](../docs/designs/planner.md#completeness-boundary)
for the known causes and their corpus pins.

## Loader design notes (why some things work the way they do)

- The loader does not call `SchemaSet.Create`; it hands the runner raw, unregistered
  `OperatorSchema` values, so `schemaRejection` scenarios load as ordinary data and fail only where
  the design says they should — at registration, inside the runner.
- JSON is parsed with `System.Text.Json` (in-box on `net10.0`) — no new package dependency. Property
  names are case-sensitive camelCase, matching every example in this document exactly.
